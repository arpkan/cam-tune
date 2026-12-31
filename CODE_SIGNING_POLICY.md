# Code Signing & Verification Policy — CamTune

Official CamTune release binaries are currently **unsigned**. Free code signing via the SignPath Foundation is not yet active for this project; this policy will be updated when code signing is enabled in a future release.

## 1. Scope & Artifact Verification

This policy applies to **CamTune**, an open-source Windows 11 webcam tuning and live preview desktop utility (part of the [SnapDeck](https://github.com/arpkan/snap-deck) suite).

- **Release artifacts:** Official tagged release builds (`v*.*.*`) produced automatically by public GitHub Actions CI workflows from this repository (`CamTune-win-arm64.exe`, `CamTune-win-x64.exe`, `CamTune.Module.dll`, and `SHA256SUMS.txt`).
- **Digital signatures & SmartScreen:** Release binaries are not yet Authenticode-signed, so Windows SmartScreen may display an *"Unknown publisher"* warning on first launch (*More info → Run anyway*).
- **Integrity & provenance verification:** Every tagged release from v2.6.0 on includes:
  - `SHA256SUMS.txt` generated directly in GitHub Actions for checksum verification (also enforced by SnapDeck's in-app module updater).
  - Signed [GitHub Artifact Attestations](https://docs.github.com/en/actions/security-guides/using-artifact-attestations-to-establish-provenance-for-builds) (SLSA build provenance via `actions/attest`), verifiable with the GitHub CLI:
    ```bash
    gh attestation verify CamTune-win-x64.exe --repo arpkan/cam-tune
    ```
- **Untrusted builds:** Local developer builds, pull-request preview builds, untagged commits, or third-party binaries not built from this repository's source tree are not official releases.

## 2. Team Roles & Release Approval

This project is maintained by a solo developer. Multi-Factor Authentication (MFA) is enforced on the GitHub maintainer account.

| Role | Member | Responsibility |
|---|---|---|
| **Author / Committer** | `@arpkan` | Writes and commits open-source code to the public repository. |
| **Reviewer** | `@arpkan` | Reviews all changes and external pull requests before merging to `main`. |
| **Approver** | `@arpkan` | Reviews and tags official releases published via GitHub Actions. |

## 3. Privacy Policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

- **100% offline & local:** CamTune makes no network connections, never records or uploads webcam video, and collects zero telemetry, analytics, or personal data.
- **Local storage:** Settings and camera presets are stored portably beside the executable in `camtune-settings.json` and can be removed completely by deleting the file or application folder.

## 4. License & Clean Removal

- Licensed under the [MIT License](LICENSE).
- **Installation & Removal:** Standalone portable executable with no installer or background service. To uninstall cleanly, turn off *Start with Windows* in Settings (if enabled), quit the app from the tray, and delete `CamTune.exe` and `camtune-settings.json`.
