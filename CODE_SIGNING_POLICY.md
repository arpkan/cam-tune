# Code Signing Policy — CamTune

Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

## 1. Scope & Signed Artifacts

This policy applies to **CamTune**, an open-source Windows 11 webcam tuning and live preview desktop utility (part of the [SnapDeck](https://github.com/arpkan/snap-deck) suite).

- **Signed binaries:** Official tagged release builds (`v*.*.*`) produced automatically by public GitHub Actions CI workflows from this repository (`CamTune-win-arm64.exe`, `CamTune-win-x64.exe`, `CamTune.Module-win-arm64.dll`, `CamTune.Module-win-x64.dll`).
- **Not signed:** Local developer builds, pull-request preview builds, untagged commits, or third-party binaries not built from this repository's source tree.
- **Certificate publisher:** Signed binaries display **SignPath Foundation** as the digital signature publisher.

## 2. Team Roles & Release Approval

This project is maintained by a solo developer. Multi-Factor Authentication (MFA) is enforced on both GitHub and SignPath accounts.

| Role | Member | Responsibility |
|---|---|---|
| **Author / Committer** | `@arpkan` | Writes and commits open-source code to the public repository. |
| **Reviewer** | `@arpkan` | Reviews all changes and external pull requests before merging to `main`. |
| **Approver** | `@arpkan` | Verifies the tagged GitHub Actions build artifact and manually approves each signing request in SignPath before publication. |

## 3. Privacy Policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

- **100% offline & local:** CamTune makes no network connections, never records or uploads webcam video, and collects zero telemetry, analytics, or personal data.
- **Local storage:** Settings and camera presets are stored portably beside the executable in `camtune-settings.json` and can be removed completely by deleting the file or application folder.

## 4. License & Clean Removal

- Licensed under the [MIT License](LICENSE).
- **Installation & Removal:** Standalone portable executable with no installer or background service. To uninstall cleanly, turn off *Start with Windows* in Settings (if enabled), quit the app from the tray, and delete `CamTune.exe` and `camtune-settings.json`.
