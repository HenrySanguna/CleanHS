namespace CleanHS.Core;

public enum Language { Es, En }

/// <summary>Texto en los dos idiomas de la app.</summary>
public sealed record LocalizedText(string Es, string En)
{
    public string Get(Language lang) => lang == Language.Es ? Es : En;
    public override string ToString() => Es;
}

public enum RuleCategory { Residue, Cache, Large, Orphan }

public enum RuleMode { Basic, Advanced }

public enum Risk { Safe, Review }

public enum ActionType
{
    DeleteFolder,
    EmptyFolder,
    RunCommand,
    RecycleBin,
    DeleteService,
    DeleteScheduledTask,
    DeleteRunEntry,
    DeleteUninstallEntry,
    DeleteSecurityCenterEntry,
}

public enum FindingKind { Path, Command, RecycleBin, Service, ScheduledTask, RunEntry, UninstallEntry, SecurityCenter }

public sealed class RuleCondition
{
    /// <summary>La regla aplica solo si NINGUNO de estos programas está instalado.</summary>
    public string[]? AppNotInstalled { get; init; }

    /// <summary>La regla aplica solo si ALGUNO de estos programas está instalado.</summary>
    public string[]? AppInstalled { get; init; }
}

public sealed class CommandSpec
{
    public string File { get; init; } = "";
    public string[] Args { get; init; } = [];
    public bool IgnoreExitCode { get; init; }
}

public sealed class RuleAction
{
    public ActionType Type { get; init; } = ActionType.DeleteFolder;
    public CommandSpec[]? Commands { get; init; }

    /// <summary>Tras ejecutar los comandos, borra también las rutas de la regla.</summary>
    public bool ThenDelete { get; init; }

    /// <summary>Para EmptyFolder: solo borra entradas sin cambios en estas horas.</summary>
    public int? MinAgeHours { get; init; }

    /// <summary>Servicios que se detienen antes y se reinician después.</summary>
    public string[]? StopServices { get; init; }
}

public sealed class Rule
{
    public string Id { get; init; } = "";
    public LocalizedText Name { get; init; } = new("", "");
    public string[] Paths { get; init; } = [];
    public RuleCategory Category { get; init; }
    public RuleMode Mode { get; init; }
    public Risk Risk { get; init; }
    public RuleCondition? Condition { get; init; }
    public RuleAction Action { get; init; } = new();
    public string[]? BlockingProcesses { get; init; }
    public bool? RequiresAdmin { get; init; }
    public LocalizedText Explain { get; init; } = new("", "");
}

public sealed record InstalledApp(
    string DisplayName,
    string? Publisher,
    string? InstallLocation,
    string RegistryKey,
    bool IsBroken);

/// <summary>Un elemento encontrado por el escaneo que se puede limpiar.</summary>
public sealed class Finding
{
    public required string Id { get; init; }
    public string? RuleId { get; init; }
    public required FindingKind Kind { get; init; }
    public required LocalizedText Title { get; init; }
    public required LocalizedText Explain { get; init; }
    public RuleCategory Category { get; init; }
    public RuleMode Mode { get; init; }
    public Risk Risk { get; init; }
    public bool RequiresAdmin { get; init; }
    public IReadOnlyList<string> Paths { get; init; } = [];

    /// <summary>Servicio, tarea, clave de registro o GUID de WMI, según el tipo.</summary>
    public string? Target { get; init; }

    /// <summary>Nombre del valor de registro (entradas de arranque).</summary>
    public string? TargetValue { get; init; }

    public long? SizeBytes { get; set; }
    public bool SizeIncomplete { get; set; }
    public DateTime? NewestWriteUtc { get; set; }
    public IReadOnlyList<string> BlockingProcesses { get; init; } = [];
    public RuleAction Action { get; init; } = new();
}

public sealed class ScanResult
{
    public required IReadOnlyList<Finding> Findings { get; init; }
    public required IReadOnlyList<InstalledApp> InstalledApps { get; init; }
    public DateTime ScannedAtUtc { get; init; } = DateTime.UtcNow;
    public IReadOnlyList<string> Skipped { get; init; } = [];
}

public sealed record ScanProgress(LocalizedText Stage, double Fraction, string? Current = null);

public enum ResultStatus { Done, Partial, Failed, Skipped, Simulated }

public sealed class ExecutionResult
{
    public required string FindingId { get; init; }
    public string? RuleId { get; init; }
    public FindingKind Kind { get; init; }
    public string Title { get; init; } = "";
    public string Paths { get; init; } = "";
    public ResultStatus Status { get; init; }
    public long BytesFreed { get; init; }
    public string Message { get; init; } = "";
}
