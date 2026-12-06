using CleanHS.Core;

namespace CleanHS.Core.Tests;

public class RunningAppsTests
{
    private static Finding F(string id, params string[] blocking) => new()
    {
        Id = id,
        Kind = FindingKind.Path,
        Title = new(id, id),
        Explain = new("", ""),
        BlockingProcesses = blocking,
    };

    [Fact]
    public void Groups_blocked_findings_by_friendly_app_and_leaves_the_rest_ready()
    {
        var npm = F("npm", "node");
        var pnpm = F("pnpm", "node");
        var vscode = F("vscode", "Code");
        var edge = F("edge", "msedge");
        var temp = F("temp");

        var blocked = RunningApps.Blocking([npm, pnpm, vscode, edge, temp], ["node", "msedge"]);

        Assert.Equal(2, blocked.Count);
        Assert.Equal("Herramientas de programación (Node.js)", blocked[0].App.Name.Es);
        Assert.Equal([npm, pnpm], blocked[0].Findings);
        Assert.Equal("Microsoft Edge", blocked[1].App.Name.Es);
        Assert.Equal([edge], blocked[1].Findings);
    }

    [Fact]
    public void Processes_of_the_same_app_are_one_entry_and_match_ignoring_case()
    {
        var docker = F("docker", "Docker Desktop", "com.docker.backend");

        var blocked = RunningApps.Blocking([docker], ["docker desktop", "com.docker.backend"]);

        var app = Assert.Single(blocked);
        Assert.Equal("Docker Desktop", app.App.Name.En);
        Assert.Equal([docker], app.Findings);
    }

    [Fact]
    public void Unknown_process_falls_back_to_its_own_name_with_a_generic_hint()
    {
        var a = F("a", "weirdapp");
        var b = F("b", "weirdapp");

        var blocked = RunningApps.Blocking([a, b], ["weirdapp"]);

        var app = Assert.Single(blocked);
        Assert.Equal("weirdapp", app.App.Name.Es);
        Assert.Equal([a, b], app.Findings);
        Assert.False(string.IsNullOrWhiteSpace(app.App.HowToClose.Es));
    }

    [Fact]
    public void Every_blocking_process_in_the_catalog_has_a_friendly_name()
    {
        var unknown = RuleCatalog.LoadEmbedded().Rules
            .SelectMany(r => r.BlockingProcesses ?? [])
            .Where(p => !RunningApps.IsKnown(p))
            .Distinct()
            .ToList();

        Assert.Empty(unknown);
    }
}
