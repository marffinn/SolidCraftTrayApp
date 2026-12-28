# Codebase Index

## Project at a glance

SolidCraft Auto-Sync is a Windows Forms tray application that watches all tracked and non-ignored untracked files in a selected local Git repository, creates Git commits, and synchronizes them with the configured remote. It gates synchronization on file stability and availability; incoming updates are applied automatically only as safe fast-forwards when the repository is clean and idle. The desktop UI is implemented in C#; background watching and Git operations are performed by a bundled Windows PowerShell script.

- **Solution:** `SolidCraftTrayApp.sln`
- **Application project:** `SolidCraftTrayApp/SolidCraftTrayApp.csproj`
- **Target:** `net8.0-windows`, Windows Forms
- **Current app/installer version:** `1.1.0`
- **Tests:** No test project is currently present in the solution.

## Source and project files

| Path | Role |
| --- | --- |
| `SolidCraftTrayApp/Program.cs` | Process entry point. Initializes WinForms and starts `MainForm`; recognizes `--background` for startup in the tray. |
| `SolidCraftTrayApp/MainForm.cs` | Main UI and application coordinator: compact dashboard and tray menu, repository setup, watcher process lifecycle, status and upload progress, active sync file list, and startup registry setting. Activity remains in the per-user log file, not in an on-screen log window. |
| `SolidCraftTrayApp/MainForm.resx` | Windows Forms resource file associated with the main form. |
| `SolidCraftTrayApp/Scripts/SolidCraft-AutoPush.ps1` | Background watcher. Detects all non-ignored repository file changes, waits for idle/unlocked state, stages and commits changes, reports Git push progress, and automatically applies clean fast-forward updates only. |
| `SolidCraftTrayApp/SolidCraftTrayApp.csproj` | .NET target/framework settings, application version and icon, and copy/publish rules for the icon and watcher script. |
| `SolidCraftTrayApp/app.ico` | Application, window, and installer icon. |
| `SolidCraftTrayApp.sln` | Visual Studio solution containing the application project. |

## Runtime flow

1. `Program.Main` configures Windows Forms and creates `MainForm`.
2. `MainForm` builds the compact dashboard and tray icon, loads per-user configuration, and interprets watcher log updates for status, push progress, and the active sync file list.
3. On first setup, the user selects a local repository. The app verifies it with Git and saves the repository path, `origin` URL, and current branch.
4. Starting the watcher launches Windows PowerShell hidden with `SolidCraft-AutoPush.ps1` and the saved configuration path.
5. The watcher checks all tracked and non-ignored untracked files of any type. After file activity settles, it stages repository changes, commits them, and pushes to the branch checked out when the watcher starts.
6. While the repository is idle and clean, the watcher fetches remote-tracking metadata and applies incoming commits only with `git merge --ff-only`; no confirmation dialog is shown. Non-fast-forward updates remain unapplied.
7. The app reads the log file to update dashboard status, Git-reported push progress, and tray icon. The user can stop the watcher or exit the tray app.

### Important behavior

- If unrelated files are already staged, the watcher skips the automatic commit rather than committing the unrelated staged changes.
- A successful local commit remains in the repository when a push fails; retries wait for idle files. Remote changes are applied automatically only when the repository is clean and Git can fast-forward safely.
- All Git non-ignored files are in scope; `.gitignore` and Git global excludes remain respected.
- Git authentication comes from the user's existing Git configuration/credential manager; the app does not collect credentials.
- Closing the dashboard hides the window in the tray. The tray menu provides open, start, stop, repository change, Windows startup, and exit actions.

## MainForm areas

`SolidCraftTrayApp/MainForm.cs` is the primary integration point. Useful methods include:

| Method or type | Responsibility |
| --- | --- |
| `BuildWindow` / `BuildTray` | Construct the dashboard and notification-area menu/icon. |
| `ConfigureRepository` / `RunGit` | Select a repository and read its Git root, origin, and current branch. |
| `StartWatcher` / `StopWatcher` | Launch or signal the PowerShell watcher. |
| `RefreshStatus` / `InterpretLogLine` / `SetState` | Read watcher log updates and translate them into UI and tray state. |
| `SetStartup` / `IsStartupEnabled` | Manage the current user's Windows sign-in startup entry. |
| `ProgressPill` | Draw the stage progress fill in the dashboard. |

## Installer and documentation

| Path | Role |
| --- | --- |
| `Build-Installer.ps1` | The single repository-root installer command: publishes a clean self-contained `win-x64` build and invokes Inno Setup. |
| `Installer/SolidCraftTrayApp.iss` | Inno Setup definition: per-user installation, shortcuts, icon, launch-after-setup, and startup-entry cleanup on uninstall. |
| `README.md` | User-facing purpose, prerequisites, setup, usage, build, and installer instructions. |
| `screenshot.png`, `screenshot 2.png` | Screenshots displayed in the README. |
| `.gitignore` | Excludes Visual Studio state, `bin`/`obj`, generated installer output, and local runtime logs/configuration. |

## Build and package commands

Build the application from the repository root:

```powershell
dotnet build .\SolidCraftTrayApp\SolidCraftTrayApp.csproj --configuration Release
```

Build the self-contained Windows x64 installer (requires .NET 8 SDK and Inno Setup 7 or 6):

```powershell
powershell -ExecutionPolicy Bypass -File .\Build-Installer.ps1
```

Generated publish files and the installer are written under `artifacts/`, which is ignored by Git.

## Per-user runtime data

The app and watcher use `%APPDATA%\SolidCraftAutoPush`:

- `settings.json` — selected repository, remote, and branch metadata.
- `autopush.log` — timestamped watcher and Git operation activity, used for dashboard status and progress (not displayed as a UI log window).
- `stop.requested` — temporary stop signal for the watcher process.

## Repository outline

```text
.
├── Build-Installer.ps1
├── CODEBASE_INDEX.md
├── Installer/
│   └── SolidCraftTrayApp.iss
├── README.md
├── SolidCraftTrayApp.sln
└── SolidCraftTrayApp/
	├── MainForm.cs
	├── MainForm.resx
	├── Program.cs
	├── Scripts/
	│   └── SolidCraft-AutoPush.ps1
	├── SolidCraftTrayApp.csproj
	└── app.ico
```
