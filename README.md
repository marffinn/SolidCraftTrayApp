# SolidCraft Auto-Sync Tray App

A small Windows notification-area companion for Git repositories. It watches a selected local repository and its subfolders, creates timestamped commits for file changes, and pushes those commits to the configured remote. It waits for repository files to be stable and available before committing or synchronizing. Incoming GitHub changes are applied automatically only when the local repository is clean and Git can fast-forward safely; the app never asks for merge confirmation.

The app is a Windows Forms application targeting .NET 8. The PowerShell watcher is bundled with the app and runs hidden; no console window is left open.

## Features

- Compact dashboard with status, upload progress, and a list of the changed/new files included in the active commit and push; activity is recorded to a log file without an on-screen activity log.
- Branded application icon in the executable, window, and tray; closing the dashboard hides it in the tray.
- Optional launch at Windows sign-in, starting directly in the tray.
- Watches all tracked and non-ignored untracked files of every file type throughout the selected repository and its subfolders, waits for file activity to settle, and creates timestamped commits.
- Pushes local commits to the configured `origin` remote after files have been stable, clean, and available. Failed pushes are retried.
- Checks for incoming commits only while the repository is idle. Clean repositories are updated automatically with `git merge --ff-only`; local edits, locked files, local-ahead commits, or diverged history are never overwritten and require manual reconciliation where necessary.
- Files excluded by `.gitignore` or Git's global exclude rules are not included. Empty folders are not tracked by Git.
- If changes are already staged before the watcher creates its commit, it skips the automatic commit rather than mixing your staged work into its own commit.
- Uses the user's existing Git / Git Credential Manager authentication. No GitHub token or password is embedded or stored by the app.

## Requirements

- Windows 10 or later.
- Git for Windows installed and available on `PATH`.
- A local Git repository with an `origin` remote and a checked-out branch.
- .NET 8 SDK and Visual Studio 2022 with the **.NET desktop development** workload to build from source.
- Inno Setup 7 or 6 only if you want to build the installer.

## Build

Open `SolidCraftTrayApp.sln` in Visual Studio and build the `SolidCraftTrayApp` project using **Release**. Or run:

```powershell
dotnet build .\SolidCraftTrayApp\SolidCraftTrayApp.csproj --configuration Release
```

The app bundles `app.ico` and `Scripts\SolidCraft-AutoPush.ps1` into the output directory.

## First launch

1. Run `SolidCraftTrayApp.exe`.
2. On first launch, choose your local Git repository using the setup prompt or Settings button.
3. The app reads the repository's `origin` remote and current branch; it does not ask for a GitHub password or token.
4. Click **Start** to watch all non-ignored files and synchronize after they have been idle for 10 seconds. Pushes and safe fast-forward pulls happen automatically without confirmation windows. Enable **Start automatically when I sign in to Windows** to launch it in the tray at sign-in.
5. Close the dashboard to hide it in the notification area. Double-click the tray icon to reopen it. Use **Exit** in the tray menu to stop the watcher and close the app.

## Synchronisation behaviour

- The watcher uses Git status to detect changes anywhere in the repository, waits for file activity to settle, then stages all non-ignored changes (`git add -A -- .`) regardless of file extension. This includes additions, edits, renames, and deletions. Git-ignored files and empty folders are not synchronized.
- Changes already staged before the watcher commits are left untouched; the watcher skips its automatic commit until you commit or unstage them.
- The watcher waits 10 seconds after the last observed file change, checks that repository files are available and the working tree is clean, then commits/pushes. Push retries use the same idle checks.
- It checks GitHub for incoming commits only while the repository is idle. Fetching only updates Git's remote-tracking ref; it does not change working files.
- When incoming commits exist, the watcher rechecks the remote and local idle state, then applies them silently with `git merge --ff-only`. It never force-pushes, rebases, or overwrites local work. If the branch cannot fast-forward, the watcher logs the issue and leaves the repository unchanged.
- If local history has commits that GitHub does not, a pull cannot fast-forward and is left for manual reconciliation. The app reports this in the activity log.
- Windows cannot reliably tell whether every application has an unchanged file open. The watcher combines a 10-second no-change period, a clean Git worktree, and exclusive-access checks to avoid syncing actively written or locked files; stop the watcher while editing workflows that keep files open without locking them.

## Installer

Install Inno Setup 7 or 6, then run from the project root:

```powershell
powershell -ExecutionPolicy Bypass -File .\Build-Installer.ps1
```

The build script publishes a self-contained `win-x64` build and creates an installer under `artifacts\installer`. The installer is per-user and does not require administrator privileges.

## Configuration and logs

User data lives outside the installation directory under `%APPDATA%\SolidCraftAutoPush`:

- `settings.json` — selected local repository, remote and branch.
- `autopush.log` — watcher and Git activity; it is not shown in the dashboard.
- `stop.requested` — temporary stop signal.

These files are machine/user-specific and must not be committed or distributed. Git authentication remains in the user's own Git Credential Manager / credential store.
