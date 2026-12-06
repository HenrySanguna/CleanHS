namespace CleanHS.Core;

/// <summary>A program the user must close, described for non-technical people.</summary>
public sealed record AppToClose(LocalizedText Name, LocalizedText HowToClose, IReadOnlyList<string> Processes);

public sealed record BlockedApp(AppToClose App, IReadOnlyList<Finding> Findings);

public static class RunningApps
{
    private static readonly IReadOnlyList<AppToClose> Known =
    [
        new(new("Microsoft Edge", "Microsoft Edge"),
            new("Cierra todas sus ventanas. Si sigue abierto, haz clic derecho en el icono de Edge junto al reloj y elige «Cerrar Microsoft Edge».",
                "Close all its windows. If it is still open, right-click the Edge icon next to the clock and choose \"Close Microsoft Edge\"."),
            ["msedge"]),
        new(new("Google Chrome", "Google Chrome"),
            new("Cierra todas sus ventanas. Si sigue abierto, haz clic derecho en el icono de Chrome junto al reloj y elige «Salir».",
                "Close all its windows. If it is still open, right-click the Chrome icon next to the clock and choose \"Exit\"."),
            ["chrome"]),
        new(new("Visual Studio Code", "Visual Studio Code"),
            new("Guarda tu trabajo y cierra todas sus ventanas.", "Save your work and close all its windows."),
            ["Code"]),
        new(new("Herramientas de programación (Node.js)", "Developer tools (Node.js)"),
            new("Las usan editores de código, terminales y asistentes de programación. Ciérralos, o deja este elemento para otro momento.",
                "Code editors, terminals and coding assistants use them. Close those, or leave this item for later."),
            ["node"]),
        new(new("Claude", "Claude"),
            new("Haz clic derecho en su icono junto al reloj y elige «Salir».", "Right-click its icon next to the clock and choose \"Quit\"."),
            ["claude"]),
        new(new("Docker Desktop", "Docker Desktop"),
            new("Haz clic derecho en la ballena junto al reloj y elige «Quit Docker Desktop».",
                "Right-click the whale next to the clock and choose \"Quit Docker Desktop\"."),
            ["Docker Desktop", "com.docker.backend", "com.docker.build"]),
        new(new("Stremio", "Stremio"),
            new("Cierra su ventana y, si aparece junto al reloj, ciérralo también desde ahí.",
                "Close its window and, if it shows next to the clock, quit it from there too."),
            ["stremio", "stremio-runtime"]),
    ];

    private static readonly LocalizedText GenericHow = new("Cierra el programa y vuelve a intentarlo.", "Close the program and try again.");

    public static bool IsKnown(string process) =>
        Known.Any(a => a.Processes.Contains(process, StringComparer.OrdinalIgnoreCase));

    public static AppToClose For(string process) =>
        Known.FirstOrDefault(a => a.Processes.Contains(process, StringComparer.OrdinalIgnoreCase))
        ?? new AppToClose(new(process, process), GenericHow, [process]);

    /// <summary>Programs in <paramref name="running"/> that block some of the findings, each with the findings it blocks, in selection order.</summary>
    public static IReadOnlyList<BlockedApp> Blocking(IEnumerable<Finding> findings, IReadOnlyCollection<string> running)
    {
        var blocked = new List<(AppToClose App, List<Finding> Findings)>();
        foreach (var finding in findings)
        {
            foreach (var process in finding.BlockingProcesses)
            {
                if (!running.Contains(process, StringComparer.OrdinalIgnoreCase)) continue;
                var app = For(process);
                var entry = blocked.FirstOrDefault(b => b.App.Name == app.Name);
                if (entry.App is null) blocked.Add(entry = (app, []));
                if (!entry.Findings.Contains(finding)) entry.Findings.Add(finding);
            }
        }
        return blocked.Select(b => new BlockedApp(b.App, b.Findings)).ToList();
    }
}
