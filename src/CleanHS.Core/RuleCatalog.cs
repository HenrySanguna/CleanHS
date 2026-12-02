using System.Text.Json;
using System.Text.Json.Serialization;

namespace CleanHS.Core;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
}

public sealed class RuleCatalog
{
    private sealed class CatalogFile
    {
        public int Version { get; init; }
        public List<Rule> Rules { get; init; } = [];
    }

    private readonly Dictionary<string, Rule> _byId;

    public int Version { get; }
    public IReadOnlyList<Rule> Rules { get; }

    private RuleCatalog(int version, List<Rule> rules)
    {
        Version = version;
        Rules = rules;
        _byId = rules.GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
    }

    public Rule? Find(string? id) => id is not null && _byId.TryGetValue(id, out var r) ? r : null;

    public static RuleCatalog Parse(string json)
    {
        var file = JsonSerializer.Deserialize<CatalogFile>(json, Json.Options)
                   ?? throw new InvalidDataException("Catálogo vacío");
        return new RuleCatalog(file.Version, file.Rules);
    }

    public static RuleCatalog LoadEmbedded()
    {
        using var stream = typeof(RuleCatalog).Assembly.GetManifestResourceStream("CleanHS.Core.Catalog.rules.json")
                           ?? throw new InvalidOperationException("No se encontró el catálogo embebido");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Errores de forma del catálogo. Se ejecuta en las pruebas y al cargar.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in Rules)
        {
            var where = $"regla '{r.Id}'";
            if (string.IsNullOrWhiteSpace(r.Id)) errors.Add("regla sin id");
            if (!ids.Add(r.Id)) errors.Add($"{where}: id duplicado");
            if (string.IsNullOrWhiteSpace(r.Name.Es) || string.IsNullOrWhiteSpace(r.Name.En)) errors.Add($"{where}: falta el nombre en algún idioma");
            if (string.IsNullOrWhiteSpace(r.Explain.Es) || string.IsNullOrWhiteSpace(r.Explain.En)) errors.Add($"{where}: falta la explicación en algún idioma");

            var needsPaths = r.Action.Type is ActionType.DeleteFolder or ActionType.EmptyFolder || r.Action.ThenDelete;
            if (needsPaths && r.Paths.Length == 0) errors.Add($"{where}: la acción necesita rutas");
            if (r.Action.Type == ActionType.RunCommand && (r.Action.Commands is null || r.Action.Commands.Length == 0))
                errors.Add($"{where}: runCommand sin comandos");
            if (r.Action.Type is not (ActionType.DeleteFolder or ActionType.EmptyFolder or ActionType.RunCommand))
                errors.Add($"{where}: el catálogo solo admite deleteFolder, emptyFolder y runCommand");

            foreach (var p in r.Paths)
            {
                if (!p.StartsWith('%')) errors.Add($"{where}: la ruta '{p}' debe empezar por una variable (%LOCALAPPDATA%, %PROGRAMDATA%...)");
                var segments = p.Split('\\', StringSplitOptions.RemoveEmptyEntries);
                if (segments.Length < 2 && r.Action.Type != ActionType.EmptyFolder) errors.Add($"{where}: la ruta '{p}' apunta a una raíz completa");
                if (segments.Take(segments.Length - 1).Any(s => s.Contains('*') || s.Contains('?')))
                    errors.Add($"{where}: comodines solo en el último segmento");
            }
        }
        return errors;
    }
}
