using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CleanHS.Core;

internal enum OpenOutcome { Opened, Missing, Redirected, Failed }

internal sealed class OpenResult : IDisposable
{
    private const uint DirectoryAttribute = 0x10, ReparsePointAttribute = 0x400;

    public OpenOutcome Outcome { get; init; }
    public SafeFileHandle? Handle { get; init; }
    public uint Attributes { get; init; }
    public int Error { get; init; }

    public bool IsDirectory => (Attributes & DirectoryAttribute) != 0;
    public bool IsLink => (Attributes & ReparsePointAttribute) != 0;

    public void Dispose() => Handle?.Dispose();
}

internal static partial class Native
{
    [StructLayout(LayoutKind.Sequential, Pack = 0)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    private const uint SHERB_NOCONFIRMATION = 0x1, SHERB_NOPROGRESSUI = 0x2, SHERB_NOSOUND = 0x4;

    public static (long Bytes, long Items) QueryRecycleBin()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? (info.i64Size, info.i64NumItems) : (0, 0);
    }

    public static int EmptyRecycleBin() =>
        SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);

    // ───────────── Acceso por handle, sin seguir enlaces ─────────────

    private const uint FileReadAttributes = 0x80, DeleteAccess = 0x10000;
    private const uint ShareRead = 0x1, ShareWrite = 0x2;
    private const uint OpenExisting = 3;
    private const uint FlagBackupSemantics = 0x02000000, FlagOpenReparsePoint = 0x00200000;
    private const int FileAttributeTagInfoClass = 9, FileDispositionInfoClass = 4, FileDispositionInfoExClass = 21;
    private const uint DispositionDelete = 0x1, DispositionPosix = 0x2, DispositionIgnoreReadOnly = 0x10;
    private const int ErrorFileNotFound = 2, ErrorPathNotFound = 3;
    private const int ErrorInvalidFunction = 1, ErrorNotSupported = 50, ErrorInvalidParameter = 87;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTagInfo
    {
        public uint FileAttributes;
        public uint ReparseTag;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileDispositionInfoEx
    {
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileDispositionInfo
    {
        public byte DeleteFile;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition,
        uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, out FileAttributeTagInfo info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref FileDispositionInfoEx info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref FileDispositionInfo info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileSizeEx(SafeFileHandle handle, out long size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder buffer, uint size, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetLongPathNameW(string path, StringBuilder buffer, uint size);

    /// <summary>Prefijo \\?\ : Win32 usa el nombre tal cual, sin quitar puntos ni espacios finales y sin límite de 260.</summary>
    public static string ToExtended(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path
        : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..]
        : @"\\?\" + path;

    private static string FromExtended(string path) =>
        path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..]
        : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..]
        : path;

    /// <summary>Nombre largo de una ruta: GetFinalPathNameByHandle siempre devuelve nombres largos, nunca 8.3.</summary>
    public static string ToLongPath(string path)
    {
        var buffer = new StringBuilder(512);
        var n = GetLongPathNameW(ToExtended(path), buffer, (uint)buffer.Capacity);
        if (n > buffer.Capacity)
        {
            buffer = new StringBuilder((int)n + 1);
            n = GetLongPathNameW(ToExtended(path), buffer, (uint)buffer.Capacity);
        }
        return n == 0 ? path : FromExtended(buffer.ToString());
    }

    private static string? FinalPath(SafeFileHandle handle)
    {
        var buffer = new StringBuilder(512);
        var n = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        if (n > buffer.Capacity)
        {
            buffer = new StringBuilder((int)n + 1);
            n = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        }
        return n == 0 ? null : FromExtended(buffer.ToString());
    }

    /// <summary>
    /// Abre el elemento sin seguir enlaces y sin permitir que otro lo renombre o lo sustituya mientras esté abierto.
    /// Si la ruta real del handle no es exactamente <paramref name="expectedPath"/>, algún componente es un enlace
    /// y el resultado es <see cref="OpenOutcome.Redirected"/>.
    /// </summary>
    public static OpenResult OpenNoFollow(string expectedPath, bool forDelete)
    {
        var handle = CreateFileW(ToExtended(expectedPath), FileReadAttributes | (forDelete ? DeleteAccess : 0),
            ShareRead | ShareWrite, IntPtr.Zero, OpenExisting, FlagBackupSemantics | FlagOpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            return new OpenResult
            {
                Outcome = error is ErrorFileNotFound or ErrorPathNotFound ? OpenOutcome.Missing : OpenOutcome.Failed,
                Error = error,
            };
        }

        if (!GetFileInformationByHandleEx(handle, FileAttributeTagInfoClass, out var info, (uint)Marshal.SizeOf<FileAttributeTagInfo>()))
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            return new OpenResult { Outcome = OpenOutcome.Failed, Error = error };
        }

        var actual = FinalPath(handle);
        if (actual is null || !string.Equals(actual, expectedPath, StringComparison.OrdinalIgnoreCase))
        {
            handle.Dispose();
            return new OpenResult { Outcome = OpenOutcome.Redirected };
        }
        return new OpenResult { Outcome = OpenOutcome.Opened, Handle = handle, Attributes = info.FileAttributes };
    }

    public static long FileLength(SafeFileHandle handle) => GetFileSizeEx(handle, out var size) ? size : 0;

    /// <summary>Borra lo que representa el handle (un enlace se borra como enlace). Lanza Win32Exception si falla.</summary>
    public static void DeleteByHandle(SafeFileHandle handle)
    {
        var info = new FileDispositionInfoEx { Flags = DispositionDelete | DispositionPosix | DispositionIgnoreReadOnly };
        if (SetFileInformationByHandle(handle, FileDispositionInfoExClass, ref info, (uint)Marshal.SizeOf<FileDispositionInfoEx>()))
            return;

        var error = Marshal.GetLastWin32Error();
        // FAT, exFAT y algunos recursos de red no admiten la semántica POSIX: se usa el borrado clásico.
        if (error is ErrorInvalidFunction or ErrorNotSupported or ErrorInvalidParameter)
        {
            var classic = new FileDispositionInfo { DeleteFile = 1 };
            if (SetFileInformationByHandle(handle, FileDispositionInfoClass, ref classic, (uint)Marshal.SizeOf<FileDispositionInfo>()))
                return;
            error = Marshal.GetLastWin32Error();
        }
        throw new Win32Exception(error);
    }
}

public static class ProcessRunner
{
    public sealed record Result(int ExitCode, string Output);

    /// <summary>Ejecuta un comando de sistema sin ventana y espera a que termine.</summary>
    public static Result Run(string file, IEnumerable<string> args, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"No se pudo iniciar {file}");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeout))
        {
            try { p.Kill(true); } catch { }
            return new Result(-1, "timeout");
        }
        var text = (stdout.Result + "\n" + stderr.Result).Replace("\0", "").Trim();
        return new Result(p.ExitCode, text.Length > 400 ? text[..400] : text);
    }

    /// <summary>Nombres de procesos en ejecución (sin .exe) que coinciden con la lista.</summary>
    public static IReadOnlyList<string> RunningAmong(IEnumerable<string> names)
    {
        var running = new List<string>();
        foreach (var n in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var procs = Process.GetProcessesByName(n);
            if (procs.Length > 0) running.Add(n);
            foreach (var p in procs) p.Dispose();
        }
        return running;
    }
}
