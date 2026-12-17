# SolidCraft Auto-Push Tray App

SolidCraft Auto-Push is a small Windows system-tray companion for SolidCraft projects. It watches a selected local Git repository for changes to `.sc` and `.solidcraft` design files, creates a timestamped Git commit, and pushes the commit to the repository's configured `origin` remote. A compact dashboard shows watcher status, recent activity, and push progress.

The app is a Windows Forms application targeting .NET 8. Its Git watcher is a bundled PowerShell script, so the app does not need to keep a console window open while it runs.

## Screenshots

![SolidCraft Auto-Push application window](screenshot.png)

![SolidCraft Auto-Push application screenshot](screenshot%202.png)

## What the app does

- Monitors `.sc` and `.solidcraft` files in the selected Git repository.
- Waits for file activity to settle before staging changes, then creates a timestamped commit and pushes it to GitHub using Git's configured `origin` remote and the branch checked out when the watcher starts.
- Retries unsuccessful pushes in the background, leaving the local commit in the repository so it can be pushed later.
- Shows monitoring, change-detected, commit, push, completion, and error states in the dashboard and tray icon, with recent log activity and an animated progress bar.
- Runs in the notification area. Closing the window hides it; double-click the tray icon to reopen it.
- Can optionally start the watcher when you sign in to Windows.

The watcher only stages paths ending in `.sc` or `.solidcraft`. If unrelated changes are already staged, it skips the automatic commit rather than including those staged files. Changes to matching design files are committed to the local repository, so review your repository and keep appropriate backups as you normally would. Push authentication is provided by your existing Git configuration or credential manager; the app does not ask for or store GitHub credentials.

## Requirements

- Windows 10 or later (the app targets `net8.0-windows`).
- Git for Windows installed and available on `PATH`.
- A local Git repository with an `origin` remote, a checked-out branch, and credentials that allow pushing to that remote.
- For building from source: .NET 8 SDK. To build in Visual Studio, install the **.NET desktop development** workload.
- For creating the installer: [Inno Setup 6](https://jrsoftware.org/isinfo.php).

## Build from source

Open `SolidCraftTrayApp.sln` in Visual Studio and build the `SolidCraftTrayApp` project using the **Release** configuration. Or, from the repository root, run:

```powershell
dotnet build .\SolidCraftTrayApp\SolidCraftTrayApp.csproj --configuration Release
```

The normal build output is written beneath `SolidCraftTrayApp\bin\Release\net8.0-windows`. The project bundles `app.ico` and `Scripts\SolidCraft-AutoPush.ps1` with the app output.

## Create the Windows installer

Install Inno Setup 6, then run this command from the repository root in PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File .\Installer\Build-Installer.ps1
```

The script publishes a self-contained `win-x64` build (the target computer does not need the .NET runtime installed) and packages it as:

```text
artifacts\installer\SolidCraftAutoPush-Setup-1.0.0.exe
```

The installer is per-user and does not require administrator privileges. It creates a Start Menu shortcut and offers an optional desktop shortcut. It can launch the app when setup finishes. Build output, published files, and installer packages are generated under `artifacts` and are excluded from Git.

## First launch and everyday use

1. Launch **SolidCraft Auto-Push** from the Start Menu or the installed executable.
2. On first launch, choose **Yes** when prompted, or click the cogwheel **Settings** button.
3. Select the local SolidCraft Git repository. It must be a Git repository with an `origin` remote and a checked-out branch; the app reads these from Git and saves the selection.
4. Click **Start** to run the watcher. The dashboard and tray icon show its current state. When a matching design file changes, the watcher waits for saving activity to settle, commits the design-file changes, and attempts to push them.
5. Click **Stop** to stop watching. Close the dashboard to keep the app running in the system tray; choose **Exit** from the tray menu to close it completely.

The tray menu also provides actions to open the dashboard, start or stop the watcher, change the repository, and toggle **Start with Windows**. The startup option applies to the current Windows user.

## Configuration and logs

User data is stored outside the installation directory, so it remains available after app updates and is not removed by uninstall:

| File | Purpose |
| --- | --- |
| `%APPDATA%\SolidCraftAutoPush\settings.json` | Selected repository path, `origin` URL, and branch information. |
| `%APPDATA%\SolidCraftAutoPush\autopush.log` | Watcher activity and Git operation results; the dashboard displays recent entries. |
| `%APPDATA%\SolidCraftAutoPush\stop.requested` | Temporary signal used to stop the background watcher. |

The watcher script is bundled at `Scripts\SolidCraft-AutoPush.ps1` beside the application. Windows PowerShell is launched hidden by the app. Uninstall removes the app's **Start with Windows** registry entry, but leaves the configuration and log files in `%APPDATA%\SolidCraftAutoPush`.

## Repository layout

```text
Installer/                         Inno Setup definition and installer build script
SolidCraftTrayApp/                 Windows Forms application project
  Scripts/SolidCraft-AutoPush.ps1  Git file watcher and auto-push logic
  app.ico                          Application icon
artifacts/                          Generated publish output and installer (not tracked)
screenshot.png                      Application screenshot
screenshot 2.png                    Additional application screenshot
```
