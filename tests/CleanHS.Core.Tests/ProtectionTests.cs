using CleanHS.Core;

namespace CleanHS.Core.Tests;

public class ProtectionTests
{
    private static ProtectedPaths Build(InstalledAppsInventory? apps = null) =>
        ProtectedPaths.Build(Fixtures.User(), apps ?? Fixtures.Apps(), new FakeEnvironment
        {
            PathDirs = [@"C:\Users\test\.local\bin", @"C:\Program Files\nodejs"],
            ProcessDirs = [@"C:\Users\test\AppData\Local\Temp\updater"],
        });

    [Theory]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Windows\System32")]
    [InlineData(@"C:\Windows\WinSxS")]
    [InlineData(@"C:\ProgramData\Microsoft\Windows")]
    [InlineData(@"C:\ProgramData\Package Cache")]
    [InlineData(@"C:\Users\test\Documents\proyecto")]
    [InlineData(@"C:\Users\test\Desktop")]
    [InlineData(@"C:\Users\test\.ssh")]
    [InlineData(@"C:\Users\test\AppData\Local")]
    [InlineData(@"C:\Users\test\AppData")]
    [InlineData(@"C:\Users\test")]
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\Users\test\AppData\Local\Microsoft\Edge\User Data\Default")]
    [InlineData(@"C:\Users\test\AppData\Local\Google\Chrome\User Data")]
    public void System_and_user_data_are_protected(string path) =>
        Assert.NotNull(Build().Check(path));

    [Fact]
    public void A_folder_that_contains_a_PATH_entry_is_protected()
    {
        // La lección de .local: dentro estaba claude.exe, que está en el PATH.
        var p = Build();
        Assert.NotNull(p.Check(@"C:\Users\test\.local"));
        Assert.NotNull(p.Check(@"C:\Users\test\.local\bin"));
        Assert.NotNull(p.Check(@"C:\Program Files\nodejs"));
    }

    [Fact]
    public void Content_inside_a_PATH_folder_can_be_cleaned_by_a_rule()
    {
        // PNPM_HOME está en el PATH; su store es caché y sí se puede limpiar.
        var p = ProtectedPaths.Build(Fixtures.User(), Fixtures.Apps(), new FakeEnvironment
        {
            PathDirs = [@"C:\Users\test\AppData\Local\pnpm", @"C:\Windows", @"C:\Windows\System32"],
        });
        Assert.NotNull(p.Check(@"C:\Users\test\AppData\Local\pnpm"));
        Assert.Null(p.Check(@"C:\Users\test\AppData\Local\pnpm\store"));
        // C:\Windows en el PATH no debe anular las excepciones del árbol de Windows
        Assert.Null(p.Check(@"C:\Windows\Temp", forEmptying: true));
        Assert.Null(p.Check(@"C:\Windows\SoftwareDistribution\Download", forEmptying: true));
    }

    [Fact]
    public void The_install_folder_of_an_installed_app_and_its_parents_are_protected()
    {
        // ClockworkMod parecía residuo, pero el driver ADB seguía instalado ahí.
        var apps = Fixtures.Apps(Fixtures.App("Universal Adb Driver", @"C:\Program Files (x86)\ClockworkMod\Universal Adb Driver"));
        Assert.NotNull(Build(apps).Check(@"C:\Program Files (x86)\ClockworkMod"));
    }

    [Fact]
    public void A_broken_install_does_not_protect_its_folder()
    {
        var apps = Fixtures.Apps(Fixtures.App("Razer Cortex", @"C:\Program Files (x86)\Razer\Razer Cortex", broken: true));
        Assert.Null(Build(apps).Check(@"C:\ProgramData\Razer"));
    }

    [Theory]
    [InlineData(@"C:\Users\test\AppData\Local\NetBeans")]
    [InlineData(@"C:\ProgramData\Razer")]
    [InlineData(@"C:\Users\test\.m2\repository")]
    [InlineData(@"C:\Users\test\AppData\Local\NVIDIA\DXCache")]
    public void Normal_leftovers_are_allowed(string path) =>
        Assert.Null(Build().Check(path));

    [Fact]
    public void Temp_folders_can_be_emptied_but_not_deleted()
    {
        var p = Build();
        Assert.Null(p.Check(@"C:\Users\test\AppData\Local\Temp", forEmptying: true));
        Assert.NotNull(p.Check(@"C:\Users\test\AppData\Local\Temp"));
        Assert.Null(p.Check(@"C:\Windows\Temp", forEmptying: true));
        Assert.NotNull(p.Check(@"C:\Windows\Temp"));
        Assert.Null(p.Check(@"C:\Windows\SoftwareDistribution\Download", forEmptying: true));
    }

    [Fact]
    public void A_running_program_inside_temp_is_skipped_when_emptying()
    {
        Assert.NotNull(Build().Check(@"C:\Users\test\AppData\Local\Temp\updater"));
    }

    [Fact]
    public void Browser_crash_reports_are_the_only_allowed_part_of_the_profile()
    {
        var p = Build();
        Assert.Null(p.Check(@"C:\Users\test\AppData\Local\Microsoft\Edge\User Data\Crashpad", forEmptying: true));
        Assert.Null(p.Check(@"C:\Users\test\AppData\Local\Microsoft\Edge\User Data\Crashpad\reports\x.dmp"));
        Assert.NotNull(p.Check(@"C:\Users\test\AppData\Local\Microsoft\Edge\User Data"));
    }

    [Fact]
    public void A_tampered_user_context_is_rejected()
    {
        Assert.True(Fixtures.User().IsConsistent(@"C:\Users"));
        var evil = new UserContext(@"C:\Windows", @"C:\Windows\AppData\Local", @"C:\Windows\AppData\Roaming", @"C:\Windows\Temp");
        Assert.False(evil.IsConsistent(@"C:\Users"));
        var mixed = Fixtures.User() with { LocalAppData = @"C:\Windows" };
        Assert.False(mixed.IsConsistent(@"C:\Users"));
    }
}
