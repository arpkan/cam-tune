<div align="center">

<img src="assets/camtune.png" alt="CamTune Icon" width="76" />

# CamTune

**A lightweight, native Windows 11 floating widget for live webcam control — focus, exposure, white balance, image adjustments, 1-tap presets, automatic restore, and a side-docked live preview.**

Built as a design-matched sibling app to [**AudioRoute**](https://github.com/arpkan/audio-route) with **C# + WPF on .NET 8** using direct **Windows DirectShow & Media Foundation COM interop** — zero third-party NuGet dependencies, compiled natively for both **ARM64** and **x64**.

[![Build & Release](https://github.com/arpkan/cam-tune/actions/workflows/build-and-release.yml/badge.svg)](https://github.com/arpkan/cam-tune/actions/workflows/build-and-release.yml)
[![Latest Release](https://img.shields.io/github/v/release/arpkan/cam-tune?label=release&color=0078d4)](https://github.com/arpkan/cam-tune/releases)
![Platform](https://img.shields.io/badge/Windows%2011-ARM64%20%7C%20x64-0078d4)
![Stack](https://img.shields.io/badge/.NET%208-C%23%20%2F%20WPF-512bd4)
[![License: MIT](https://img.shields.io/badge/license-MIT-2ea44f)](LICENSE)

</div>

---

## Preview

<p align="center">
  <img src="assets/camtune-preview.png" alt="CamTune Side-Docked Live Preview" width="660" />
  <br />
  <sub><strong>Side-Docked Live Preview</strong> — Opens outward to the Left or Right at the exact card height without moving any slider, with Fit/Fill crop, Mirror flip, and instant webcam LED teardown</sub>
</p>

<table>
  <tr>
    <td align="center" width="33%">
      <img src="assets/camtune-dark.png" alt="CamTune Dark Mode — Lens Tab" width="275" />
      <br />
      <sub><strong>Dark Mode (Lens)</strong> — 1-tap camera &amp; preset bar, manual-override dots &amp; smart Auto-to-Manual sliders</sub>
    </td>
    <td align="center" width="33%">
      <img src="assets/camtune-light.png" alt="CamTune Light Mode — Image Tab" width="275" />
      <br />
      <sub><strong>Light Mode (Image)</strong> — Live Windows 11 theme sync, green Image controls &amp; Kelvin tabular readouts</sub>
    </td>
    <td align="center" width="33%">
      <img src="assets/camtune-settings.png" alt="CamTune Settings & Aliases" width="275" />
      <br />
      <sub><strong>Settings</strong> — Drag-to-reorder cameras, IR auto-hide, Fluent switches &amp; per-monitor UI scaling</sub>
    </td>
  </tr>
</table>

---

## What It Solves

- **Live Tuning During Active Meetings:** Windows 11 buries webcam controls inside legacy UVC dialogs or heavy vendor suites. CamTune talks directly to `IAMCameraControl` and `IAMVideoProcAmp` without locking the video stream, so you can tune **Focus**, **Exposure**, **Zoom**, **Brightness**, **Contrast**, **White Balance**, **Saturation**, **Sharpness**, and ePTZ while **Microsoft Teams**, **Zoom**, **Google Meet**, or **OBS** is streaming.
- **Steady, Fixed-Position Controls & Compact Footprint:** Toggling **Live Preview**, opening the floating **Save Preset** popover, switching `Lens` / `Image` / `More` / `All` tabs, or opening **Settings** never moves controls under your pointer (`ΔX = 0 px`, `ΔY = 0 px`).
- **Remembers Your Camera Tuning Across Reboots & Wake:** USB webcams commonly reset to factory defaults after a reboot or sleep/wake. CamTune automatically persists your latest per-camera slider values & `Auto` flags (plus 1-tap presets with `4.5 s` Undo delete) and re-applies them cleanly on startup and wake.

---

## Engineering Highlights

| Area | Implementation |
| --- | --- |
| **DirectShow & Media Foundation COM** | Custom zero-dependency COM bindings for `ICreateDevEnum`, `IAMCameraControl`, `IAMVideoProcAmp`, and Media Foundation `IMFSourceReader` (`MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING`)—**zero external NuGet packages**. |
| **Dual-MTA Thread Isolation** | Runs DirectShow camera writes (with coalesced latest-value queuing) and Media Foundation frame capture (NV12/YUY2/MJPG → BGRA32 via Windows Frame Server) on dedicated MTA threads so WPF slider scrubbing stays silky smooth. |
| **Sidecar Live Preview Engine** | Dynamically detects available work area on the active display (`MONITORINFOEX.rcWork`), docks the preview drawer outward to Left or Right at bound card height, and atomically offsets `SetWindowPos` so controls remain pixel-pinned. |
| **Native ARM64 & x64 Single-File Builds** | Cross-compiles self-contained standalone executables for both `win-arm64` (`PE 0xAA64`, zero Prism emulation) and `win-x64` (`PE 0x8664`) via `build.ps1` and GitHub Actions CI/CD with SHA-256 checksums. |
| **Windows 11 & AudioRoute Suite Parity** | Shared Fluent Layered Glass app/header/tray icons, Fluent Dark/Light live theme sync (`AppsUseLightTheme`), free 2-axis edge/corner `Thumb` resizing (`340–760 px`), per-monitor remembered scaling (`85%–160%`), physical-pixel multi-monitor persistence, cached dual-state tray icon, global hotkey (`Ctrl+Alt+N`), single-instance guard, and `--diagnose` hardware self-test. |

---

## Architecture

```mermaid
flowchart LR
    UI["MainWindow (WPF STA)<br/>Sidecar Preview · Tabbed Deck · Live Theme"]
    Cam["CameraEngine (MTA Thread)<br/>Coalesced IAMCameraControl & IAMVideoProcAmp"]
    MF["MediaFoundationPreview (MTA Thread)<br/>IMFSourceReader · Windows Frame Server"]
    Sys["System Integration<br/>TrayIcon · Global Hotkey · Wake Restore"]
    Store["SettingsManager<br/>Portable camtune-settings.json · Presets · Last Values"]

    UI <-->|Async Coalesced Writes / Snapshots| Cam
    UI <-->|Latest-Frame BGRA32 Render| MF
    UI <--> Sys
    UI <--> Store
```

---

## Quick Start

### Option 1: Download Prebuilt Executable (Zero Install)
Grab the latest standalone binary from [**GitHub Releases**](https://github.com/arpkan/cam-tune/releases):
- **`CamTune-win-arm64.exe`** — Native Windows 11 ARM64 (Snapdragon / Copilot+ PCs)
- **`CamTune-win-x64.exe`** — Native Windows 11 / 10 x64 (Intel / AMD)

Place `CamTune.exe` in any writable folder and run it. Settings, aliases, presets, and last camera values are saved automatically beside the executable in `camtune-settings.json`.

**Uninstall:** Turn off *Start with Windows* in Settings (if enabled), quit CamTune from the tray icon, and delete `CamTune.exe` and `camtune-settings.json`.

### Option 2: Build from Source
Requires [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows:

```powershell
# Build both win-arm64 and win-x64 single-file executables into dist\
.\build.ps1 -Arch all

# Or build a single target
.\build.ps1 -Arch arm64
.\build.ps1 -Arch x64
```

### Option 3: Run It Inside SnapDeck
[**SnapDeck**](https://github.com/arpkan/snap-deck) hosts the whole suite in one edge rail and drawer. Click **`+`** on its rail and install CamTune from the Module Catalog, or drop `CamTune.Module.dll` from the [latest release](https://github.com/arpkan/cam-tune/releases/latest) into SnapDeck's `modules\` folder.

> **Quick Controls:** Press **`Ctrl+Alt+N`** anywhere to show/hide CamTune, **`Ctrl +` / `Ctrl -` / `Ctrl 0`** to scale per monitor, **scroll wheel** over any slider to step values, **double-click** any property label to reset that single control, or run `CamTune.exe --diagnose` for a DirectShow + Media Foundation hardware self-test.

---

## Project Structure & Documentation

```text
cam-tune/
├── CamTune.csproj                          # .NET 8 WPF multi-RID project (win-arm64; win-x64)
├── CamTune.Module.csproj                  # Same source, built as a SnapDeck module
├── module/                                # CamTuneSnapModule.cs: adapter for SnapDeck
├── build.ps1                               # Native ARM64 / x64 single-file build script
├── .github/workflows/build-and-release.yml # Automated CI build & GitHub Release + SHA-256 sums
├── assets/                                 # Fluent Layered Glass app/tray icons & preview screenshots
├── src/
│   ├── App.cs                              # Single-instance mutex, wakeup event & --diagnose self-test
│   ├── CameraEngine.cs                     # Dedicated MTA DirectShow engine with coalesced writes
│   ├── DirectShowInterop.cs                # Direct COM bindings (IAMCameraControl, IAMVideoProcAmp)
│   ├── MediaFoundationPreview.cs           # Zero-dependency IMFSourceReader live preview grabber
│   ├── HotkeyManager.cs                    # Win32 global hotkey (Ctrl+Alt+N show/hide)
│   ├── MainWindow.cs                       # Sidecar preview, tabbed controls, 2-axis resize & Settings
│   ├── Models.cs                           # Camera property, preset & settings persistence models
│   ├── SettingsManager.cs                  # Portable camtune-settings.json & Windows Startup key
│   ├── ThemePalette.cs                     # AudioRoute-unified Dark/Light palettes & alias shortener
│   └── TrayIconManager.cs                  # Dual-state live-badge tray icon & quick context menu
└── docs/
    ├── cam-tune-spec-v2.html               # Full architecture & UX specification
    └── cam-tune-ui-v2.html                 # Interactive browser-based UI prototype
```

### Companion Apps
- [**SnapDeck**](https://github.com/arpkan/snap-deck) (`Ctrl+Alt+D`) — Host app that shows all four widgets together in one edge rail and drawer, with pop-out windows and saved dashboard layouts.
- [**AudioRoute**](https://github.com/arpkan/audio-route) — Sibling Windows 11 floating widget for 1-tap system audio switching and isolated per-app speaker & mic routing, sharing the same Fluent design system and multi-monitor engine.
- [**CalQuick**](https://github.com/arpkan/cal-quick) — Sibling Windows 11 floating Month calendar widget with natural-text quick-add, side-docked Day Agenda, 2-way Outlook.com + Google Calendar sync, and zero-OAuth Public Holidays & `.ics` feeds.
- [**TimePulse**](https://github.com/arpkan/time-pulse) (`Ctrl+Alt+T`) — Sibling floating widget with 3 world clocks, live weather, and a color-scaled visual timer.

---

## Code Signing & Verification

Official release binaries are built automatically from tagged commits by public GitHub Actions workflows and are currently **unsigned**. On first run, Windows SmartScreen may show an *"Unknown publisher"* warning (choose *More info → Run anyway* only if you downloaded from the official releases page).

Every release from v2.6.0 on includes `SHA256SUMS.txt` and signed [GitHub Artifact Attestations](https://docs.github.com/en/actions/security-guides/using-artifact-attestations-to-establish-provenance-for-builds) (SLSA build provenance):

```powershell
# Verify build provenance with GitHub CLI
gh attestation verify CamTune-win-x64.exe --repo arpkan/cam-tune
```

See [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md) for verification details, release approval roles, and privacy policy.

---

## License

Released under the [MIT License](LICENSE).
