# Clipt (step 1: core recorder)

Tray app that keeps the last 30s of your screen in a rolling buffer. Press **Alt + F10** to save it as an MP4.

## Build
1. Push this folder to a GitHub repo (branch `main`).
2. Open the **Actions** tab, run **Build Clipt** (it also runs on every push).
3. Download the artifact for your PC (`Clipt-win-arm64` or `Clipt-win-x64`), unzip, run `Clipt.exe`.

## Use
- Tray icon: double-click or Alt+F10 saves a clip. Right-click for pause, open folder, quit.
- Clips go to `Videos\Clipt`.
- Settings: `%AppData%\Clipt\settings.json` (fps, bitrate, buffer length, encoder, max height, hotkey).
- Log: `%AppData%\Clipt\log.txt` (send this if anything fails).
