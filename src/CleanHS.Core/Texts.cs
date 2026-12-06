namespace CleanHS.Core;

/// <summary>Textos del motor en los dos idiomas.</summary>
public static class Texts
{
    public static readonly LocalizedText StageRules = new("Comprobando reglas conocidas…", "Checking known rules…");
    public static readonly LocalizedText StageHeuristic = new("Buscando carpetas sin dueño…", "Looking for ownerless folders…");
    public static readonly LocalizedText StageMeasuring = new("Midiendo carpetas…", "Measuring folders…");
    public static readonly LocalizedText StageOrphans = new("Buscando servicios y tareas rotas…", "Looking for broken services and tasks…");
    public static readonly LocalizedText StageDone = new("Listo", "Done");

    public static readonly LocalizedText RecycleBinTitle = new("Papelera de reciclaje", "Recycle Bin");
    public static readonly LocalizedText HeuristicExplain = new(
        "No coincide con ningún programa instalado ni con ninguna regla conocida, y no se ha modificado en más de un año. Revísala antes de borrarla.",
        "It doesn't match any installed program or known rule, and hasn't changed in over a year. Check it before deleting.");

    public static readonly LocalizedText ProtectedNow = new("Ahora está protegida", "It is now protected");
    public static readonly LocalizedText NotInRule = new("La ruta no pertenece a la regla", "The path does not belong to the rule");
    public static readonly LocalizedText UnknownRule = new("Regla desconocida", "Unknown rule");
    public static readonly LocalizedText ConditionChanged = new("La condición de la regla ya no se cumple", "The rule condition no longer holds");
    public static readonly LocalizedText NotOrphanAnymore = new("Ya no es un elemento huérfano", "It is no longer orphaned");
    public static readonly LocalizedText NotHeuristic = new("La carpeta ya no cumple los criterios", "The folder no longer meets the criteria");
    public static readonly LocalizedText CancelledUac = new("Cancelado: no se concedió permiso de administrador", "Cancelled: administrator permission was not granted");
    public static readonly LocalizedText Simulated = new("Simulación: no se borró nada", "Simulation: nothing was deleted");
    public static readonly LocalizedText Redirected = new("La ruta real no coincide (pasa por un enlace); no se borró", "The real path does not match (it goes through a link); nothing was deleted");
    public static readonly LocalizedText InUse = new("Algunos archivos estaban en uso y se saltaron", "Some files were in use and were skipped");
}
