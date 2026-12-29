---
description: GitHub integration, CI verification, and release workflow rules for CamTune (arpkan/cam-tune).
---

# CamTune Workspace Rules — GitHub Workflow

Include GitHub (`arpkan/cam-tune`, default branch `main`) as a standard part of our development, verification, and release workflow for this repository.

## Tooling
- Use **`wsl gh`** for all GitHub CLI operations (issues, PRs, Actions runs, releases, and repository metadata), since `gh` is installed and authenticated inside WSL.

## Day-to-Day Sync & Commits
- Keep local work synced with `origin/main` once changes are built and verified (e.g., via `.\build.ps1 -Arch all` or the targeted architecture).
- Use clear, concise commit messages (e.g., `feat:`, `fix:`, `docs:`, `chore:`).
- Keep `README.md`, `docs/cam-tune-spec-v2.html`, `docs/cam-tune-ui-v2.html`, and GitHub repo metadata (About description and topics) aligned when user-facing features or milestones change.
- Never commit build outputs (`bin/`, `obj/`, `dist/`, `*.exe`) or local user state (`camtune-settings.json`, `settings.json`, `*.bak*`, `docs/qa-test-report*.html`).

## GitHub Actions Verification
- Every push to `main` runs `.github/workflows/build-and-release.yml` (**Build & Release (ARM64 + x64)**), producing `CamTune-win-arm64.exe`, `CamTune-win-x64.exe`, and `SHA256SUMS.txt`.
- After pushing to `main` or a version tag, verify the workflow run succeeds:
  ```powershell
  wsl gh run list -R arpkan/cam-tune --limit 5
  ```
- Inspect failures promptly with `wsl gh run view <run-id> -R arpkan/cam-tune --log-failed`.

## Tagging & GitHub Releases
- Push commits to `main` first, then push the version tag separately (`git tag vX.Y.Z; git push origin vX.Y.Z`) so the `push.tags: ['v*']` trigger fires reliably and attaches release assets.
- Verify the published release and its attached binaries (`CamTune-win-arm64.exe`, `CamTune-win-x64.exe`, `SHA256SUMS.txt`):
  ```powershell
  wsl gh release view vX.Y.Z -R arpkan/cam-tune
  ```
- If a tag push fails to trigger the release workflow, trigger it manually against the tag ref:
  ```powershell
  wsl gh workflow run build-and-release.yml -R arpkan/cam-tune --ref vX.Y.Z
  ```
