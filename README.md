# CamTune

**A lightweight, native Windows 11 floating widget for live webcam control — focus, exposure, white balance, image adjustments, 1-tap presets, and a zero-shift side-docked live preview.**

Built as a design-matched sibling app to **AudioRoute** with **C# + WPF on .NET 8** using direct **Windows DirectShow & Media Foundation COM interop** — zero third-party NuGet dependencies, compiled natively for both **ARM64** and **x64**.

## Highlights (v2.0)

- **Works Live During Meetings:** Uses DirectShow `IAMCameraControl` and `IAMVideoProcAmp` directly without locking the video stream, so you can adjust **Focus**, **Exposure**, **Zoom**, **Brightness**, **Contrast**, **White Balance**, **Saturation**, **Sharpness**, and ePTZ while Teams, Zoom, Meet, or OBS is active.
- **Zero-Shift Side-Docked Live Preview:** Toggling preview opens a sidecar drawer outward (left when right-docked, right when left-docked) matching the exact card height without shifting any slider or button (`DeltaX_controls = 0 px`, `DeltaY = 0 px`). Includes `Fit / Fill` crop toggle, horizontal `Mirror` toggle, outer-edge resize grip (`200–480 px`), and instant webcam LED release when collapsed or hidden to tray.
- **Compact Zero-Jump Tabbed Controls (~318 px):** Unified 2-row Camera + Presets top bar paired with steady-height `Lens` · `Image` · `More` · `All` tabs, manual-override indicator dots, smart Auto-to-Manual sliders, mouse-wheel stepping, tabular readouts (`K` suffix for White Balance), and double-click label reset.
- **Zero-Shift Floating Save Preset, Auto-Restore & Undo Delete:** `+ Save` opens a floating overlay popover with 1-tap quick names (`Day`, `Night`, `Close-up`, `Meeting`); deleting any preset shows a non-resizing `4.5 s` Undo toast. Last camera slider values are automatically remembered per camera and re-applied on app startup and Windows sleep/wake (configurable in Settings).
- **AudioRoute Visual & Ergonomic Parity:** Live Windows 11 Dark/Light/Auto theme sync, free 2-axis edge/corner resizing (`340–760 px` wide, Auto-fit or custom height), per-monitor remembered vector scaling (`85%–160%`, `Ctrl +` / `Ctrl -` / `Ctrl 0`), physical-pixel multi-monitor persistence, drag-to-reorder camera aliases, Fluent pill toggle switches, system tray dual-state live badge, global hotkey (`Ctrl+Alt+N` show/hide), and portable `settings.json`.

## Build from Source

Requires [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows:

```powershell
# Build both win-arm64 and win-x64 single-file executables into dist\
.\build.ps1 -Arch all

# Or build a single target
.\build.ps1 -Arch arm64
.\build.ps1 -Arch x64
```
