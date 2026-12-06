using System.Globalization;
using CleanHS.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CleanHS.App.Localization;

/// <summary>
/// Textos de la interfaz en español e inglés. En XAML:
/// Text="{Binding [scan], Source={x:Static loc:Loc.Instance}}". Cambiar Language refresca todos los enlaces.
/// </summary>
public sealed class Loc : ObservableObject
{
    public static Loc Instance { get; } = new();

    // Español si Windows está en español o si el formato regional lo es (habitual: Windows en inglés configurado en España).
    private Language _language =
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" || CultureInfo.CurrentCulture.TwoLetterISOLanguageName == "es"
            ? Language.Es : Language.En;

    public Language Language
    {
        get => _language;
        set
        {
            if (SetProperty(ref _language, value))
            {
                OnPropertyChanged("Item[]");
                OnPropertyChanged(nameof(Culture));
            }
        }
    }

    public CultureInfo Culture => Language == Language.Es ? CultureInfo.GetCultureInfo("es-ES") : CultureInfo.GetCultureInfo("en-US");

    public string this[string key] =>
        Strings.TryGetValue(key, out var t) ? (Language == Language.Es ? t.Es : t.En) : key;

    public string Format(string key, params object[] args) => string.Format(Culture, this[key], args);

    public static string Bytes(long? bytes)
    {
        if (bytes is null) return "—";
        double v = bytes.Value;
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        var fmt = i >= 3 ? "0.0" : "0";
        return v.ToString(fmt, Instance.Culture) + " " + units[i];
    }

    private static readonly Dictionary<string, (string Es, string En)> Strings = new()
    {
        ["app_subtitle"] = ("Limpieza de restos de Windows", "Windows leftovers cleaner"),
        ["mode_advanced"] = ("Modo avanzado", "Advanced mode"),
        ["mode_basic_hint"] = ("Modo básico: solo lo que es 100 % seguro.", "Basic mode: only what is 100% safe."),
        ["mode_advanced_hint"] = ("Modo avanzado: añade cachés de desarrollo, elementos grandes, restos del sistema y carpetas para revisar.",
                                  "Advanced mode: adds developer caches, large items, system leftovers and folders to review."),
        ["home_title"] = ("Libera espacio sin romper nada", "Free up space without breaking anything"),
        ["home_text"] = ("CleanHS busca restos de programas que ya desinstalaste y cachés que se regeneran solas. Nada se borra sin que lo revises antes.",
                         "CleanHS finds leftovers of programs you already uninstalled and caches that rebuild themselves. Nothing is deleted until you review it."),
        ["disk_free"] = ("{0} libres de {1} en {2}", "{0} free of {1} on {2}"),
        ["scan"] = ("Analizar el equipo", "Scan this PC"),
        ["scanning"] = ("Analizando el equipo", "Scanning this PC"),
        ["cancel"] = ("Cancelar", "Cancel"),
        ["results_found"] = ("Se pueden recuperar {0}", "{0} can be recovered"),
        ["results_count"] = ("{0} elementos encontrados", "{0} items found"),
        ["results_selected"] = ("Seleccionado: {0} en {1} elementos", "Selected: {0} in {1} items"),
        ["select_safe"] = ("Marcar lo seguro", "Select safe items"),
        ["select_none"] = ("Desmarcar todo", "Clear selection"),
        ["simulate"] = ("Simular", "Simulate"),
        ["clean"] = ("Limpiar seleccionados", "Clean selected"),
        ["back"] = ("Volver", "Back"),
        ["group_residue"] = ("Restos de programas desinstalados", "Leftovers of uninstalled programs"),
        ["group_cache"] = ("Cachés que se regeneran solas", "Caches that rebuild themselves"),
        ["group_large"] = ("Elementos grandes: decides tú", "Large items: your call"),
        ["group_orphan"] = ("Servicios, tareas y registro rotos", "Broken services, tasks and registry entries"),
        ["risk_safe"] = ("Seguro", "Safe"),
        ["risk_review"] = ("Revisar", "Review"),
        ["admin"] = ("Administrador", "Administrator"),
        ["partial"] = ("parcial", "partial"),
        ["size_unknown"] = ("Tamaño desconocido", "Unknown size"),
        ["empty_title"] = ("Todo limpio", "All clean"),
        ["empty_text"] = ("No hay nada que limpiar en este modo.", "Nothing to clean in this mode."),
        ["running"] = ("Limpiando", "Cleaning"),
        ["simulating"] = ("Simulando", "Simulating"),
        ["done_freed"] = ("Liberados {0}", "{0} freed"),
        ["done_simulated"] = ("Simulación: se liberarían {0}", "Simulation: {0} would be freed"),
        ["done_summary"] = ("{0} completados · {1} con avisos · {2} saltados", "{0} completed · {1} with warnings · {2} skipped"),
        ["issues"] = ("Elementos con avisos", "Items with warnings"),
        ["open_log"] = ("Abrir registro", "Open log"),
        ["new_scan"] = ("Nuevo análisis", "New scan"),
        ["confirm_title"] = ("Confirmar limpieza", "Confirm cleanup"),
        ["confirm_text"] = ("Vas a borrar {0} en {1} elementos. Esto no se puede deshacer.", "You are about to delete {0} in {1} items. This cannot be undone."),
        ["confirm_admin"] = ("Windows te pedirá permiso de administrador para la parte de sistema.", "Windows will ask for administrator permission for the system part."),
        ["confirm_ok"] = ("Borrar", "Delete"),
        ["blocking_title"] = ("Algunos programas siguen abiertos", "Some programs are still open"),
        ["blocking_text"] = ("Estos programas están usando archivos que quieres borrar. Ciérralos y la limpieza seguirá sola, o limpia ahora el resto y deja estos elementos para otro momento.",
                             "These programs are using files you want to delete. Close them and the cleanup will continue by itself, or clean the rest now and leave these items for later."),
        ["blocking_text_all"] = ("Estos programas están usando los archivos que quieres borrar. Ciérralos y la limpieza seguirá sola.",
                                 "These programs are using the files you want to delete. Close them and the cleanup will continue by itself."),
        ["blocking_waiting"] = ("Esperando a que los cierres…", "Waiting for you to close them…"),
        ["blocking_closed"] = ("Cerrado", "Closed"),
        ["open_badge"] = ("{0} está abierto", "{0} is open"),
        ["blocking_affects"] = ("Afecta a: {0}", "Affects: {0}"),
        ["blocking_skip"] = ("Limpiar el resto ({0})", "Clean the rest ({0})"),
        ["update_check"] = ("Buscar actualizaciones", "Check for updates"),
        ["update_none"] = ("Tienes la última versión.", "You have the latest version."),
        ["update_available"] = ("Hay una versión nueva: {0}", "A new version is available: {0}"),
        ["update_install"] = ("Actualizar y reiniciar", "Update and restart"),
        ["update_error"] = ("No se pudo comprobar: {0}", "Could not check: {0}"),
        ["error_title"] = ("Algo salió mal", "Something went wrong"),
        ["paths_more"] = ("y {0} rutas más", "and {0} more paths"),
        ["version"] = ("Versión {0}", "Version {0}"),
        ["privacy"] = ("Sin telemetría: CleanHS no envía nada a ningún sitio.", "No telemetry: CleanHS sends nothing anywhere."),
        ["status_done"] = ("Hecho", "Done"),
        ["status_partial"] = ("Parcial", "Partial"),
        ["status_failed"] = ("Falló", "Failed"),
        ["status_skipped"] = ("Saltado", "Skipped"),
        ["status_simulated"] = ("Simulado", "Simulated"),
    };
}
