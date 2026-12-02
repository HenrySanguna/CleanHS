using System.Text.Json;
using CleanHS.Core;
using Velopack;

namespace CleanHS.App;

public static class Program
{
    /// <summary>
    /// Tres formas de arrancar:
    ///   CleanHS.exe                          → interfaz
    ///   CleanHS.exe --elevated plan.json     → proceso de administrador, sin ventana
    ///   CleanHS.exe --scan resultado.json    → escaneo en modo consola, para pruebas
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        // Debe ir lo primero: Velopack usa estos arranques para instalar, actualizar y desinstalar.
        VelopackApp.Build().Run();

        if (args.Length >= 2 && args[0] == "--elevated")
            return ElevatedHost.Run(args[1]);

        if (args.Length >= 2 && args[0] == "--scan")
            return RunConsoleScan(args[1]);

        var app = new App();
        app.InitializeComponent();
        return app.Run(new MainWindow());
    }

    private static int RunConsoleScan(string outputPath)
    {
        try
        {
            var scanner = Scanner.CreateDefault();
            var result = scanner.ScanAsync().GetAwaiter().GetResult();
            var export = new
            {
                result.ScannedAtUtc,
                InstalledApps = result.InstalledApps.Count,
                TotalBytes = result.Findings.Sum(f => f.SizeBytes ?? 0),
                Findings = result.Findings
                    .OrderByDescending(f => f.SizeBytes ?? 0)
                    .Select(f => new
                    {
                        f.Id, f.RuleId, f.Kind, Title = f.Title.Es, f.Category, f.Mode, f.Risk, f.RequiresAdmin,
                        f.Paths, f.SizeBytes, f.SizeIncomplete, f.NewestWriteUtc, f.BlockingProcesses,
                    }),
                result.Skipped,
            };
            File.WriteAllText(outputPath, JsonSerializer.Serialize(export, Json.Options));
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(outputPath, ex.ToString());
            return 1;
        }
    }
}
