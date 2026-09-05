# Release notes

Version is defined in the root [`VERSION`](VERSION) file.  
Bump that file first, then build and tag — everything else reads from it.

## Release checklist

1. Update `VERSION` (semver: `MAJOR.MINOR.PATCH`)
2. Sync visible strings if needed (About box / README badge)
3. Build:
   ```powershell
   .\scripts\build_installer.ps1
   ```
4. Commit, tag, push:
   ```powershell
   git add -A
   git commit -m "release: WaveSync vX.Y.Z"
   git tag -a vX.Y.Z -m "WaveSync vX.Y.Z"
   git push origin main --tags
   ```
5. Publish GitHub Release:
   ```powershell
   gh release create vX.Y.Z "dist/installer/WaveSync-Setup-vX.Y.Z.exe" --title "WaveSync vX.Y.Z" --notes-file RELEASE_NOTES.md
   ```

## v1.1.1

- Fix: after Bluetooth reconnect (Windows makes BT the default), laptop speakers keep playing without Stop/Start
- Rebuild audio routing off the COM notification thread (more reliable hotplug)
- Prefer side-by-side `WaveSyncEngine.dll` next to the app — do not overwrite with a stale embedded copy

## v1.1.0

- Engine reliability: output list race fix, true SPSC ring buffer, capture-format conversion
- Hotplug: no UI deadlock, hot-add while running, selection sync on stop/start
- Safer native DLL load (hash-verified, no SetDllDirectory)
- UI refreshed to match app icon (navy / purple / blue)
- Installer + version driven from single `VERSION` file
- Ring buffer unit tests in CMake
