<p align="center"><img src="src/CleanHS.App/Assets/cleanhs.png" width="96" alt="CleanHS"></p>

<h1 align="center">CleanHS</h1>

<p align="center">Limpieza de restos de Windows sin romper nada · <a href="#english">English below</a></p>

---

CleanHS busca restos de programas que ya desinstalaste (carpetas en `ProgramData`, `AppData`, servicios y tareas rotas) y cachés que se regeneran solas (shaders, npm, Maven, Windows Update…). **No borra nada sin que lo revises antes.**

## Descarga

En [Releases](https://github.com/HenrySanguna/CleanHS/releases):

| Archivo | Para quién |
| --- | --- |
| `…-win-Setup.exe` | Uso habitual. Se instala sin pedir administrador y se actualiza sola. |
| `CleanHS-Portable.exe` | Para usar una vez o desde un USB. No instala nada. |

**Aviso de Windows:** CleanHS aún no está firmado digitalmente, así que Windows mostrará «Windows protegió su PC». Pulsa **Más información → Ejecutar de todas formas**.

## Cómo protege tu equipo

- **Dos modos.** El básico solo muestra lo que es 100 % seguro. El avanzado añade cachés de desarrollo, elementos grandes (Docker, máquinas virtuales, SDK de Android) y carpetas «para revisar».
- **Rutas protegidas en código.** Windows, tus documentos, perfiles de navegador, carpetas del `PATH`, carpetas de programas instalados, procesos en marcha y cualquier carpeta con un repositorio `.git` no se tocan nunca, diga lo que diga una regla.
- **No sigue enlaces.** Un junction o enlace simbólico se borra como enlace, sin tocar lo que hay al otro lado.
- **Simulación.** El botón «Simular» recorre todo el proceso sin borrar nada.
- **Administrador solo al final.** La app corre como usuario normal; pide permiso solo para borrar lo de sistema, y ese proceso vuelve a validar cada regla con su propio catálogo.
- **Copias de lo pequeño.** Antes de tocar servicios o registro exporta un `.reg` y crea un punto de restauración.
- **Registro de todo** en `%LOCALAPPDATA%\CleanHS\logs`.
- **Sin telemetría.** No envía nada a ningún sitio.

## Desarrollo

Requisitos: SDK de .NET 10.

```powershell
dotnet test tests/CleanHS.Core.Tests          # pruebas del motor
dotnet run --project src/CleanHS.App          # interfaz
src/CleanHS.App/bin/Debug/net10.0-windows/CleanHS.exe --scan resultado.json   # escaneo sin interfaz
```

Las reglas están en [`src/CleanHS.Core/Catalog/rules.json`](src/CleanHS.Core/Catalog/rules.json). Para publicar una versión: `git tag v1.0.0 && git push --tags`; GitHub Actions genera el instalador y el portable.

---

<a id="english"></a>

## English

CleanHS finds leftovers of programs you already uninstalled and caches that rebuild themselves, and **never deletes anything until you review it**. Download the installer or the portable `.exe` from [Releases](https://github.com/HenrySanguna/CleanHS/releases). It is not code-signed yet: on the SmartScreen warning choose **More info → Run anyway**.

Safety: basic mode only shows 100% safe items; protected paths (Windows, documents, browser profiles, `PATH` folders, installed programs, running processes, `.git` repositories) are hard-coded and can't be overridden by any rule; links are never followed; a dry-run mode is available; only the system part asks for administrator rights and re-validates every rule; registry changes are backed up first; every action is logged; no telemetry.

## Licencia · License

[MIT](LICENSE) © 2026 Henry Sanguna
