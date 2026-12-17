# SolidCraft Auto-Push Tray App

A compact Windows Forms tray application for the SolidCraft Git auto-push watcher.

## Build
- Visual Studio 2022
- Install the **.NET desktop development** workload and .NET 8 SDK.
- Open `SolidCraftTrayApp.sln`.
- Build using Release configuration.

## Create a Windows installer
- Install [Inno Setup 6](https://jrsoftware.org/isinfo.php).
- Run `powershell -ExecutionPolicy Bypass -File .\Installer\Build-Installer.ps1` from the repository root.
- The script publishes a self-contained `win-x64` build and creates `artifacts\installer\SolidCraftAutoPush-Setup-1.0.0.exe`.

The installer is per-user (no administrator prompt), adds a Start Menu shortcut, and offers an optional desktop shortcut. It can launch the app after setup. Uninstall removes the app's Windows sign-in startup entry but keeps the user's configuration and logs under `%APPDATA%\SolidCraftAutoPush`.

The main window is intentionally compact (300 × 150 client area), with a circular LED, pill-shaped activity bar, three-line recent activity view, and Start / Stop / Settings controls. Closing the window hides it in the notification area. Double-click the tray icon to reopen it.

## First launch
Choose **Settings** to select the local SolidCraft Git repository. The app reads its `origin` URL and current branch, then stores configuration in `%APPDATA%\SolidCraftAutoPush\settings.json`.

Use the tray menu's **Start with Windows** option to enable or disable sign-in startup. The watcher is launched with hidden PowerShell (`CreateNoWindow` and `WindowStyle.Hidden`).

The watcher script is bundled under `Scripts`. Logs are stored at `%APPDATA%\SolidCraftAutoPush\autopush.log`.
