using CleanHS.Core;

namespace CleanHS.Core.Tests;

public class OrphanTests
{
    private static string? FreeDriveRoot() =>
        Enumerable.Range('D', 'Z' - 'D' + 1).Select(c => $"{(char)c}:\\").FirstOrDefault(r => !Directory.Exists(r));

    [Fact]
    public void A_missing_file_on_an_available_drive_is_definitely_missing()
    {
        using var t = new TempDir();
        Assert.True(PathUtil.IsDefinitelyMissing(Path.Combine(t.Root, "gone.exe")));
        Assert.False(PathUtil.IsDefinitelyMissing(t.File("x", "here.exe")));
    }

    [Fact]
    public void A_file_on_an_absent_drive_is_not_definitely_missing()
    {
        var free = FreeDriveRoot();
        if (free is null) return;
        Assert.False(PathUtil.IsDefinitelyMissing(free + @"Tools\app.exe"));
    }

    [Theory]
    [InlineData(@"\\no-such-host\share\app.exe")]
    [InlineData(@"\app.exe")]
    [InlineData(@"relative\app.exe")]
    public void Network_and_relative_paths_are_never_definitely_missing(string path)
    {
        Assert.False(PathUtil.IsDefinitelyMissing(path));
    }

    [Fact]
    public void Service_images_under_the_windows_folder_are_never_orphans()
    {
        using var t = new TempDir();
        var windows = t.Dir("Windows");

        Assert.False(OrphanDetector.IsOrphanServiceImage(Path.Combine(windows, "System32", "gone.exe"), windows));
        Assert.False(OrphanDetector.IsOrphanServiceImage(Path.Combine(t.Root, "svchost.exe"), windows));
        Assert.True(OrphanDetector.IsOrphanServiceImage(Path.Combine(t.Root, "Vendor", "gone.exe"), windows));
    }

    [Fact]
    public void An_install_on_an_absent_drive_is_not_broken()
    {
        var free = FreeDriveRoot();
        if (free is null) return;
        Assert.False(InstalledAppsInventory.IsBroken(free + "Games", null));
        Assert.False(InstalledAppsInventory.IsBroken(free + "Games", free + @"Games\uninstall.exe"));
    }

    [Fact]
    public void An_install_whose_folder_and_uninstaller_are_gone_is_broken()
    {
        using var t = new TempDir();
        var location = Path.Combine(t.Root, "Gone");
        Assert.True(InstalledAppsInventory.IsBroken(location, null));
        Assert.True(InstalledAppsInventory.IsBroken(location, Path.Combine(location, "unins000.exe")));
        Assert.True(InstalledAppsInventory.IsBroken(location, "msiexec.exe /x {00000000-0000-0000-0000-000000000000}"));
    }

    [Fact]
    public void An_install_with_a_surviving_uninstaller_or_folder_is_not_broken()
    {
        using var t = new TempDir();
        var uninstaller = t.File("x", "Tools", "unins000.exe");
        Assert.False(InstalledAppsInventory.IsBroken(Path.Combine(t.Root, "Gone"), uninstaller));
        Assert.False(InstalledAppsInventory.IsBroken(t.Dir("Present"), null));
    }

    [Fact]
    public void An_uninstaller_on_an_absent_drive_does_not_make_the_install_broken()
    {
        var free = FreeDriveRoot();
        if (free is null) return;
        using var t = new TempDir();
        Assert.False(InstalledAppsInventory.IsBroken(Path.Combine(t.Root, "Gone"), free + @"Tools\unins000.exe"));
    }
}
