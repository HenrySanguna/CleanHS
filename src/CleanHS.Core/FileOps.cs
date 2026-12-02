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
    public string? FirstError { get; set; }

    public void Fail(Exception ex)
    {
        Errors++;
        FirstError ??= ex.Message;
    }
}

/// <summary>
/// Borrado recursivo que nunca sigue enlaces: un junction o symlink se borra como enlace,
/// sin tocar lo que hay al otro lado.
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
        DateTime? olderThanUtc = null, CancellationToken ct = default)
    {
        var stats = new DeleteStats();

        if (File.Exists(path))
        {
            DeleteFile(new FileInfo(path), simulate, stats);
            return stats;
        }

        var root = new DirectoryInfo(path);
        if (!root.Exists) return stats;

        if (root.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            if (deleteRoot && !simulate)
            {
                try { Directory.Delete(root.FullName, false); } catch (Exception ex) { stats.Fail(ex); }
            }
            return stats;
        }

        List<FileSystemInfo> children;
        try { children = root.EnumerateFileSystemInfos("*", Options).ToList(); }
        catch (Exception ex) { stats.Fail(ex); return stats; }

        foreach (var child in children)
        {
            ct.ThrowIfCancellationRequested();
            if (childGuard is not null && !childGuard(child.FullName)) { stats.Skipped++; continue; }
            if (olderThanUtc is not null && child.LastWriteTimeUtc > olderThanUtc) { stats.Skipped++; continue; }
            DeleteEntry(child, simulate, stats, ct);
        }

        if (deleteRoot && !simulate && stats.Errors == 0 && stats.Skipped == 0)
        {
            try { Directory.Delete(root.FullName, false); } catch (Exception ex) { stats.Fail(ex); }
        }
        return stats;
    }

    private static void DeleteEntry(FileSystemInfo entry, bool simulate, DeleteStats stats, CancellationToken ct)
    {
        if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            if (simulate) return;
            try
            {
                if (entry is DirectoryInfo) Directory.Delete(entry.FullName, false);
                else File.Delete(entry.FullName);
            }
            catch (Exception ex) { stats.Fail(ex); }
            return;
        }

        if (entry is FileInfo f)
        {
            DeleteFile(f, simulate, stats);
            return;
        }

        var dir = (DirectoryInfo)entry;
        List<FileSystemInfo> children;
        try { children = dir.EnumerateFileSystemInfos("*", Options).ToList(); }
        catch (Exception ex) { stats.Fail(ex); return; }

        foreach (var c in children)
        {
            ct.ThrowIfCancellationRequested();
            DeleteEntry(c, simulate, stats, ct);
        }

        if (simulate) return;
        try
        {
            if (dir.Attributes.HasFlag(FileAttributes.ReadOnly)) dir.Attributes &= ~FileAttributes.ReadOnly;
            Directory.Delete(dir.FullName, false);
        }
        catch (Exception ex) { stats.Fail(ex); }
    }

    private static void DeleteFile(FileInfo f, bool simulate, DeleteStats stats)
    {
        long len;
        try { len = f.Length; } catch { len = 0; }
        if (simulate)
        {
            stats.Bytes += len;
            stats.Files++;
            return;
        }
        try
        {
            if (f.Attributes.HasFlag(FileAttributes.ReadOnly)) f.Attributes &= ~FileAttributes.ReadOnly;
            f.Delete();
            stats.Bytes += len;
            stats.Files++;
        }
        catch (Exception ex) { stats.Fail(ex); }
    }
}
