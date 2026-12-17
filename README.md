# SolidCraft Auto-Push Tray App

A compact Windows Forms tray application for the SolidCraft Git auto-push watcher.

## Build
- Visual Studio 2022
- Install the **.NET desktop development** workload and .NET 8 SDK.
- Open `SolidCraftTrayApp.sln`.
- Build using Release configuration.

The main window is intentionally compact (300 × 150 client area), with a circular LED, pill-shaped activity bar, three-line recent activity view, and Start / Stop / Settings controls. Closing the window hides it in the notification area. Double-click the tray icon to reopen it.

## First launch
Choose **Settings** to select the local SolidCraft Git repository. The app reads its `origin` URL and current branch, then stores configuration in `%APPDATA%\SolidCraftAutoPush\settings.json`.

Use the tray menu's **Start with Windows** option to enable or disable sign-in startup. The watcher is launched with hidden PowerShell (`CreateNoWindow` and `WindowStyle.Hidden`).

The watcher script is bundled under `Scripts`. Logs are stored at `%APPDATA%\SolidCraftAutoPush\autopush.log`.
