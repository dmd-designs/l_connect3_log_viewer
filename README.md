# L-Connect 3 Log Viewer

A Windows desktop app (WPF, .NET 10) for reading and browsing exported **L-Connect 3** log bundles — either an extracted folder or the `.zip` archive directly.

## What it reads

- **Overview** — L-Connect 3 version, system summary, detected Lian Li controllers and USB devices, active sensor assignments, log counts, and top errors.
- **Devices** — Saved controller state (fan curves, port order, fan counts, lighting colors), USB devices, and PnP hardware entries from `metadata.json`.
- **Profiles** — Fan presets, temperature-to-RPM curves, and lighting effect settings from the gzip-compressed `profile/` files.
- **Sensors** — Searchable HWiNFO sensor snapshot (`hwinfo-sensors.json`) with a toggle for valid readings only.
- **Settings** — Decompressed `common`, `L-Connect 3`, and `L-Connect-Service` configuration files plus resolved sensor choices.
- **System report** — Searchable HWiNFO hardware report (`hwinfo-report.xml`).
- **Logs** — Unified timeline across application, service, watcher, editor, SLV3, CefSharp, OpenRGB, `export.log`, and Windows `.evtx` event logs, with source/level filters, search, repeat collapsing, and full detail/exception inspection.

## Requirements

- Windows 10/11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Hack](https://sourcefoundry.org/hack/) font (used for the dark UI)

## Run

```powershell
dotnet run --project src/Lc3LogViewer/Lc3LogViewer.csproj
```

You can also pass a log folder or `.zip` path directly on the command line:

```powershell
dotnet run --project src/Lc3LogViewer/Lc3LogViewer.csproj -- "C:\path\to\L-Connect 3 log"
```

Once open, use **Open folder**, **Open zip**, or drag and drop a folder or `.zip` onto the window.

## Test

```powershell
dotnet test Lc3LogViewer.slnx
```

## Project structure

- `src/Lc3LogViewer.Core` — Parsers and loaders for CLEF/Serilog logs, text logs, `.evtx` event logs, gzip-compressed settings/profiles/device state, and HWiNFO XML/JSON.
- `src/Lc3LogViewer` — WPF desktop application.
- `tests/Lc3LogViewer.Core.Tests` — xUnit tests for the parsers and bundle loader.
