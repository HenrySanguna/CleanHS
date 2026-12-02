# CleanHS — contexto para Claude Code

App de escritorio WPF (.NET 10) que detecta y borra restos de programas desinstalados y cachés en Windows. Código abierto (MIT), interfaz en español e inglés. Autor: Henry Sanguna.

## Estructura

- `src/CleanHS.Core` — motor sin interfaz (net10.0-windows):
  - `Catalog/rules.json` — catálogo de reglas embebido (bilingüe). Validado por `RuleCatalog.Validate()` y por los tests.
  - `ProtectedPaths.cs` — lo que nunca se toca. Gana siempre sobre el catálogo. Árboles de sistema con excepciones, raíces estructurales, PATH (protege la carpeta y sus padres, no su contenido), procesos en marcha e InstallLocation (protegen también el contenido).
  - `Scanner.cs` — reglas → heurística (carpetas de primer nivel en ProgramData/AppData sin dueño y sin cambios en 365 días) → medición en paralelo → papelera → huérfanos.
  - `OrphanDetector.cs` — servicios, tareas programadas, entradas Run, desinstalaciones rotas y antivirus fantasma (WMI SecurityCenter2).
  - `Executor.cs` / `FileOps.cs` — borrado que nunca sigue junctions ni symlinks; copia `.reg` antes de tocar el registro.
  - `Plan.cs` — `CleanupRunner` (orquesta), `PlanValidator` (revalida), `ElevatedHost` (proceso `--elevated plan.json`), log CSV.
- `src/CleanHS.App` — WPF + WPF UI (Fluent) + CommunityToolkit.Mvvm + Velopack. `Program.Main` admite `--elevated <plan>` y `--scan <salida.json>`.
- `tests/CleanHS.Core.Tests` — xUnit. Incluye pruebas de seguridad: rutas protegidas, junctions, plan manipulado.

## Reglas que no se rompen

1. El proceso elevado obedece reglas, no rutas: revalida todo con su catálogo interno y con `ProtectedPaths`.
2. Ninguna regla puede apuntar a una ruta protegida (`CatalogTests.No_rule_points_at_a_protected_location`).
3. Modo básico = solo reglas `risk: safe`. Elementos `large` siempre `risk: review`.
4. Nunca cerrar programas del usuario sin preguntar.
5. Sin telemetría.

## Comandos

```powershell
dotnet build CleanHS.slnx
dotnet test tests/CleanHS.Core.Tests
dotnet run --project src/CleanHS.App
src\CleanHS.App\bin\Debug\net10.0-windows\CleanHS.exe --scan $env:TEMP\scan.json
```

En este equipo el SDK de .NET 10 está instalado por usuario en `%LOCALAPPDATA%\Microsoft\dotnet` (sin admin). Si `dotnet --list-sdks` sale vacío: `$env:DOTNET_ROOT="$env:LOCALAPPDATA\Microsoft\dotnet"; $env:PATH="$env:DOTNET_ROOT;$env:PATH"` o instalar con `winget install Microsoft.DotNet.SDK.10`.

## Notas de código

- WPF no incluye `System.IO` en los usings implícitos: está en `src/CleanHS.App/GlobalUsings.cs`.
- No editar archivos con `Get-Content`/`Set-Content` de Windows PowerShell 5.1: rompe las tildes (lee UTF-8 sin BOM como ANSI).
- Textos de la interfaz en `Localization/Loc.cs`; textos del motor en `Texts.cs` y en el catálogo.

## Pendiente

- Repositorio público en GitHub (`HenrySanguna/CleanHS`) y primera release `v1.0.0`.
- Catálogo remoto actualizable (descartado de la v1: solo catálogo embebido).
- Firma con SignPath Foundation cuando haya releases públicas.
- Revisar la interfaz con usuarios no técnicos (fase 3 del plan).
