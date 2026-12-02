using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CleanHS.Core;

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
