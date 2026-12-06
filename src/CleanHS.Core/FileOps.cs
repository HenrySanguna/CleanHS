namespace CleanHS.Core;

public sealed record SizeInfo(long Bytes, long Files, DateTime? NewestWriteUtc, bool HasGitDirectory, bool Incomplete);

/// <summary>Mide carpetas sin atravesar junctions ni enlaces simbólicos.</summary>
public static class FolderSizer
{
    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        AttributesToSkip = 0,
    };

    public static SizeInfo Measure(string path, CancellationToken ct = default)
    {
        if (File.Exists(path))
        {
            var fi = new FileInfo(path);
            return new SizeInfo(fi.Length, 1, fi.LastWriteTimeUtc, false, false);
        }

        long bytes = 0, files = 0;
        DateTime? newest = null;
        bool hasGit = false, incomplete = false;
        var stack = new Stack<DirectoryInfo>();
        var root = new DirectoryInfo(path);
        if (!root.Exists) return new SizeInfo(0, 0, null, false, false);
        if (root.Attributes.HasFlag(FileAttributes.ReparsePoint)) return new SizeInfo(0, 0, root.LastWriteTimeUtc, false, false);
        stack.Push(root);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            IEnumerable<FileSystemInfo> entries;
            try { entries = dir.EnumerateFileSystemInfos("*", Options).ToList(); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                incomplete = true;
                continue;
            }

            foreach (var e in entries)
            {
                if (e.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if (e is DirectoryInfo d)
                {
                    if (d.Name.Equals(".git", StringComparison.OrdinalIgnoreCase)) hasGit = true;
                    stack.Push(d);
                }
                else if (e is FileInfo f)
                {
                    bytes += f.Length;
                    files++;
                    var w = f.LastWriteTimeUtc;
                    if (newest is null || w > newest) newest = w;
                }
            }
        }
        return new SizeInfo(bytes, files, newest ?? root.LastWriteTimeUtc, hasGit, incomplete);
    }
}

public sealed class DeleteStats
{
    public long Bytes { get; set; }
    public long Files { get; set; }
    public long Errors { get; set; }
    public long Skipped { get; set; }
    public long Redirected { get; set; }
    public string? FirstError { get; set; }

    public void Fail(Exception ex)
    {
        Errors++;
        FirstError ??= ex.Message;
    }
}


/// <summary>
/// Borrado recursivo que nunca sale de la carpeta pedida. Cada elemento se abre por handle sin seguir enlaces
/// y su ruta real debe coincidir con la esperada: un junction o symlink se borra como enlace, y una ruta que pasa
/// por un enlace no se toca. Mientras se trabaja dentro de una carpeta, esta queda abierta y nadie puede sustituirla.
/// </summary>
public static class SafeDelete
{
    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        AttributesToSkip = 0,
    };

    /// <param name="deleteRoot">true = borra la carpeta; false = solo su contenido.</param>
    /// <param name="childGuard">Si se indica, cada hijo directo se comprueba antes de borrarlo.</param>
    /// <param name="olderThanUtc">Si se indica, solo borra hijos directos sin cambios desde esa fecha.</param>
    public static DeleteStats Run(string path, bool deleteRoot, bool simulate, Func<string, bool>? childGuard = null,
        DateTime? olderThanUtc = null, CancellationToken ct = default) =>
        RunCore(path, deleteRoot, simulate, childGuard, olderThanUtc, ct, null);

    /// <param name="beforeOpen">Solo para pruebas: se invoca justo antes de abrir cada elemento.</param>
    internal static DeleteStats RunCore(string path, bool deleteRoot, bool simulate, Func<string, bool>? childGuard,
        DateTime? olderThanUtc, CancellationToken ct, Action<string>? beforeOpen)
    {
        var stats = new DeleteStats();
        string expected;
        try { expected = Native.ToLongPath(PathUtil.Normalize(path)); }
        catch (Exception ex) { stats.Fail(ex); return stats; }

        var walk = new Walk(stats, simulate, beforeOpen, ct);
        using var root = walk.Open(expected, forDelete: deleteRoot && !simulate);
        if (root is null) return stats;

        if (root.IsLink)
        {
            if (deleteRoot && !simulate) walk.TryDelete(root);
            return stats;
        }
        if (!root.IsDirectory)
        {
            walk.DeleteFile(root);
            return stats;
        }

        walk.DeleteChildren(expected, childGuard, olderThanUtc);

        if (deleteRoot && !simulate && stats.Errors == 0 && stats.Skipped == 0 && stats.Redirected == 0)
            walk.TryDelete(root);
        return stats;
    }

    private sealed class Walk(DeleteStats stats, bool simulate, Action<string>? beforeOpen, CancellationToken ct)
    {
        public OpenResult? Open(string expected, bool forDelete)
        {
            beforeOpen?.Invoke(expected);
            var result = Native.OpenNoFollow(expected, forDelete);
            switch (result.Outcome)
            {
                case OpenOutcome.Opened:
                    return result;
                case OpenOutcome.Redirected:
                    stats.Redirected++;
                    break;
                case OpenOutcome.Failed:
                    stats.Fail(new System.ComponentModel.Win32Exception(result.Error));
                    break;
            }
            result.Dispose();
            return null;
        }

        public bool TryDelete(OpenResult entry)
        {
            try
            {
                Native.DeleteByHandle(entry.Handle!);
                return true;
            }
            catch (Exception ex)
            {
                stats.Fail(ex);
                return false;
            }
        }

        public void DeleteFile(OpenResult file)
        {
            var length = Native.FileLength(file.Handle!);
            if (!simulate && !TryDelete(file)) return;
            stats.Bytes += length;
            stats.Files++;
        }

        /// <summary>Borra el contenido de una carpeta ya abierta. Los filtros solo se aplican a sus hijos directos.</summary>
        public void DeleteChildren(string expected, Func<string, bool>? guard = null, DateTime? olderThanUtc = null)
        {
            List<FileSystemInfo> children;
            try { children = new DirectoryInfo(Native.ToExtended(expected)).EnumerateFileSystemInfos("*", Options).ToList(); }
            catch (Exception ex) { stats.Fail(ex); return; }

            foreach (var child in children)
            {
                ct.ThrowIfCancellationRequested();
                var childPath = Path.Combine(expected, child.Name);
                if (guard is not null && !guard(childPath)) { stats.Skipped++; continue; }
                if (olderThanUtc is { } cutoff && !IsOlderThan(child, childPath, cutoff)) { stats.Skipped++; continue; }
                DeleteEntry(childPath);
            }
        }

        /// <summary>Una carpeta solo es vieja si todo lo que contiene lo es; si no se puede leer entera, se considera reciente.</summary>
        private bool IsOlderThan(FileSystemInfo child, string path, DateTime cutoff)
        {
            if (child is not DirectoryInfo || child.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return child.LastWriteTimeUtc <= cutoff;
            return NewestInTree(path) is { } newest && newest <= cutoff;
        }

        private DateTime? NewestInTree(string root)
        {
            var newest = DateTime.MinValue;
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var path = pending.Pop();
                try
                {
                    var dir = new DirectoryInfo(Native.ToExtended(path));
                    if (dir.LastWriteTimeUtc > newest) newest = dir.LastWriteTimeUtc;
                    foreach (var entry in dir.EnumerateFileSystemInfos("*", Options))
                    {
                        if (entry.LastWriteTimeUtc > newest) newest = entry.LastWriteTimeUtc;
                        if (entry is DirectoryInfo && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                            pending.Push(Path.Combine(path, entry.Name));
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
                {
                    return null;
                }
            }
            return newest;
        }

        private void DeleteEntry(string expected)
        {
            using var entry = Open(expected, forDelete: !simulate);
            if (entry is null) return;

            if (entry.IsLink)
            {
                if (!simulate) TryDelete(entry);
                return;
            }
            if (!entry.IsDirectory)
            {
                DeleteFile(entry);
                return;
            }

            DeleteChildren(expected);
            if (!simulate) TryDelete(entry);
        }
    }
}
