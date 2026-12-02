using CleanHS.Core;

namespace CleanHS.Core.Tests;

public class CatalogTests
{
    [Fact]
    public void Embedded_catalog_loads_and_is_valid()
    {
        var catalog = RuleCatalog.LoadEmbedded();
        Assert.Empty(catalog.Validate());
        Assert.True(catalog.Rules.Count >= 50, $"Solo hay {catalog.Rules.Count} reglas");
    }

    [Fact]
    public void No_rule_points_at_a_protected_location()
    {
        // Ninguna ruta del catálogo, expandida para un usuario cualquiera, puede caer en zona protegida.
        var user = Fixtures.User();
        var protection = ProtectedPaths.Build(user, Fixtures.Apps(), new FakeEnvironment
        {
            WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        });
        var offenders = new List<string>();
        foreach (var rule in RuleCatalog.LoadEmbedded().Rules)
        {
            foreach (var pattern in rule.Paths)
            {
                var path = PathResolver.Expand(pattern, user);
                var reason = protection.Check(path, rule.Action.Type == ActionType.EmptyFolder);
                if (reason is not null) offenders.Add($"{rule.Id}: {path} ({reason.Es})");
            }
        }
        Assert.Empty(offenders);
    }

    [Fact]
    public void Basic_mode_only_contains_safe_rules()
    {
        var unsafeBasic = RuleCatalog.LoadEmbedded().Rules
            .Where(r => r.Mode == RuleMode.Basic && r.Risk != Risk.Safe).Select(r => r.Id).ToList();
        Assert.Empty(unsafeBasic);
    }

    [Fact]
    public void Large_items_are_never_marked_safe()
    {
        var large = RuleCatalog.LoadEmbedded().Rules.Where(r => r.Category == RuleCategory.Large).ToList();
        Assert.NotEmpty(large);
        Assert.All(large, r => Assert.Equal(Risk.Review, r.Risk));
    }

    [Fact]
    public void Validation_catches_a_rule_targeting_a_whole_root()
    {
        var catalog = RuleCatalog.Parse("""
        { "version": 1, "rules": [
          { "id": "bad", "name": { "es": "x", "en": "x" }, "explain": { "es": "x", "en": "x" },
            "paths": ["%USERPROFILE%"], "category": "residue", "mode": "basic", "risk": "safe" } ] }
        """);
        Assert.NotEmpty(catalog.Validate());
    }

    [Theory]
    [InlineData("NoxPlayer", "Nox", false)]
    [InlineData("Equinox Suite", "Nox", false)]
    [InlineData("Nox App Player", "Nox", true)]
    [InlineData("Battle.net", "Battle.net", true)]
    [InlineData("Epic Games Launcher Prerequisites (x64)", "Epic Games Launcher", true)]
    [InlineData("Microsoft Edge", "Edge", true)]
    public void Name_matching_uses_whole_words(string installed, string needle, bool expected) =>
        Assert.Equal(expected, NameMatcher.Matches(installed, needle));

    [Fact]
    public void Conditions_ignore_broken_installs()
    {
        var apps = Fixtures.Apps(
            Fixtures.App("Razer Cortex", @"C:\nope", broken: true),
            Fixtures.App("Docker Desktop", @"C:\Program Files\Docker"));
        Assert.True(Scanner.ConditionHolds(new RuleCondition { AppNotInstalled = ["Razer Cortex"] }, apps));
        Assert.False(Scanner.ConditionHolds(new RuleCondition { AppNotInstalled = ["Docker Desktop"] }, apps));
        Assert.True(Scanner.ConditionHolds(new RuleCondition { AppInstalled = ["Docker Desktop"] }, apps));
    }

    [Fact]
    public void Folder_names_are_related_to_installed_apps_by_token()
    {
        var apps = Fixtures.Apps(Fixtures.App("JDownloader 2"), Fixtures.App("Battle.net"), Fixtures.App("Mozilla Firefox", publisher: "Mozilla"));
        Assert.True(apps.LooksRelated("JDownloader 2.0"));
        Assert.True(apps.LooksRelated("Battle.net_components"));
        Assert.True(apps.LooksRelated("Mozilla"));
        Assert.False(apps.LooksRelated("IObit"));
    }

    [Theory]
    [InlineData("\"C:\\Program Files (x86)\\Razer\\Razer Cortex\\RazerCortex.exe\" -autorun", @"C:\Program Files (x86)\Razer\Razer Cortex\RazerCortex.exe")]
    [InlineData(@"C:\Program Files\Electronic Arts\EA Desktop\EABackgroundService.exe", @"C:\Program Files\Electronic Arts\EA Desktop\EABackgroundService.exe")]
    [InlineData(@"C:\Tools\app.exe --flag value", @"C:\Tools\app.exe")]
    public void Executables_are_extracted_from_command_lines(string command, string expected) =>
        Assert.Equal(expected, PathUtil.ExtractExecutable(command));
}
