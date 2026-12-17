[CmdletBinding()]
param(
    [switch]$NoPrompt,
    [string]$ConfigPath = (Join-Path $env:APPDATA 'SolidCraftAutoPush\settings.json')
)

$ErrorActionPreference = 'Stop'
$AppDir = Split-Path -Parent $ConfigPath
$LogPath = Join-Path $AppDir 'autopush.log'
$StopPath = Join-Path $AppDir 'stop.requested'
$TaskName = 'SolidCraft GitHub Auto-Push'

function Write-Log([string]$Message) {
    $line = '[{0}] {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message
    Write-Host $line
    if (!(Test-Path $AppDir)) { New-Item -ItemType Directory -Path $AppDir -Force | Out-Null }
    Add-Content -LiteralPath $LogPath -Value $line -Encoding UTF8
}

function Get-Git([string]$Repo, [string[]]$GitArgs) {
    # Windows PowerShell 5.1 can turn native stderr into a terminating
    # PowerShell error when ErrorActionPreference is Stop. Temporarily use
    # Continue so Git's FULL stdout/stderr and exit code are captured reliably.
    $previousPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $output = @(& git -C $Repo @GitArgs 2>&1 | ForEach-Object { $_.ToString() })
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }
    return [pscustomobject]@{ ExitCode = $code; Output = ($output -join [Environment]::NewLine) }
}

function Save-Settings($Settings) {
    if (!(Test-Path $AppDir)) { New-Item -ItemType Directory -Path $AppDir -Force | Out-Null }
    $Settings | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $ConfigPath -Encoding UTF8
}

try {
    if (!(Test-Path $AppDir)) { New-Item -ItemType Directory -Path $AppDir -Force | Out-Null }
    if (Test-Path $StopPath) { Remove-Item -LiteralPath $StopPath -Force -ErrorAction SilentlyContinue }

    $settings = $null
    if (Test-Path $ConfigPath) {
        try { $settings = Get-Content -LiteralPath $ConfigPath -Raw | ConvertFrom-Json } catch { $settings = $null }
    }

    if (!$settings -or !$settings.RepositoryPath -or !(Test-Path -LiteralPath $settings.RepositoryPath)) {
        if ($NoPrompt) { throw "Saved repository path is missing or invalid. Run Start-SolidCraft-AutoPush.cmd once to configure it." }
        Write-Host 'SolidCraft GitHub Auto-Push' -ForegroundColor Cyan
        Write-Host '--------------------------'
        $repo = Read-Host 'Enter the full path to your LOCAL Git repository'
        $repo = $repo.Trim().Trim('"')
        if (!(Test-Path -LiteralPath $repo -PathType Container)) { throw "Repository folder not found: $repo" }
        $top = Get-Git $repo @('rev-parse','--show-toplevel')
        if ($top.ExitCode -ne 0) { throw 'The selected folder is not a Git repository.' }
        $repo = (Resolve-Path -LiteralPath $top.Output.Trim()).Path
        $remote = Get-Git $repo @('remote','get-url','origin')
        if ($remote.ExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($remote.Output)) { throw 'Could not read the origin remote URL. Configure origin in Git first.' }
        $branch = Get-Git $repo @('branch','--show-current')
        if ($branch.ExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($branch.Output)) { throw 'Could not determine the current Git branch.' }
        $settings = [pscustomobject]@{ RepositoryPath = $repo; RemoteName = 'origin'; RemoteUrl = $remote.Output.Trim(); Branch = $branch.Output.Trim() }
        Save-Settings $settings
        Write-Host "Saved repository: $repo"
        Write-Host "Saved GitHub remote: $($settings.RemoteUrl)"
    }

    $repo = [string]$settings.RepositoryPath
    if (!(Test-Path -LiteralPath $repo -PathType Container)) { throw "Saved repository folder no longer exists: $repo" }
    $remoteName = if ($settings.RemoteName) { [string]$settings.RemoteName } else { 'origin' }
    $branchResult = Get-Git $repo @('branch','--show-current')
    if ($branchResult.ExitCode -ne 0 -or !$branchResult.Output.Trim()) { throw 'Could not determine the current branch.' }
    $branch = $branchResult.Output.Trim()
    $remoteResult = Get-Git $repo @('remote','get-url',$remoteName)
    if ($remoteResult.ExitCode -ne 0) { throw "Git remote '$remoteName' is unavailable." }
    $actualUrl = $remoteResult.Output.Trim()
    if ($settings.RemoteUrl -and $settings.RemoteUrl -ne $actualUrl) {
        Write-Log "Remote URL changed since setup; updating saved URL to $actualUrl"
        $settings.RemoteUrl = $actualUrl
        Save-Settings $settings
    }
    if ($settings.Branch -ne $branch) {
        Write-Log "Current branch is '$branch' (saved branch was '$($settings.Branch)'); watching current branch."
        $settings.Branch = $branch
        Save-Settings $settings
    }

    function Get-DesignPaths([string]$Path) {
        $r = Get-Git $Path @('ls-files','--cached','--others','--exclude-standard','-z')
        if ($r.ExitCode -ne 0) { throw "Could not enumerate Git files: $($r.Output)" }
        # Return each path as an individual pipeline item. A leading unary
        # comma would wrap the whole string[] as one nested array and cause
        # Join-Path to fail when processing a path.
        $paths = @($r.Output -split "`0" | Where-Object { $_ -and ($_ -match '(?i)\.(sc|solidcraft)$') })
        return $paths
    }
    function Get-DesignSnapshot([string]$Path) {
        $items = @(Get-DesignPaths $Path)
        $parts = New-Object System.Collections.Generic.List[string]
        foreach ($relative in $items) {
            $full = Join-Path $Path $relative
            if (Test-Path -LiteralPath $full -PathType Leaf) {
                $f = Get-Item -LiteralPath $full
                $parts.Add(('{0}|{1}|{2}' -f $relative,$f.Length,$f.LastWriteTimeUtc.Ticks))
            }
        }
        return ($parts -join "`n")
    }
    function Get-DesignStatus([string]$Path) {
        $files = @(Get-DesignPaths $Path)
        if ($files.Count -eq 0) { return '' }
        $args = @('status','--porcelain','--untracked-files=all','--') + $files
        $r = Get-Git $Path $args
        if ($r.ExitCode -ne 0) { throw "Git status failed: $($r.Output)" }
        return $r.Output.Trim()
    }

    $lastSnapshot = Get-DesignSnapshot $repo
    $pendingSince = $null
    $pushRetryAt = $null
    Write-Log 'SolidCraft Git auto-push started.'
    Write-Log "Repository: $repo"
    Write-Log "Branch: $branch"
    Write-Log "Remote: $actualUrl"
    Write-Log 'Watching .sc and .solidcraft files. Press Ctrl+C or run Stop-SolidCraft-AutoPush.cmd to stop.'

    while (!(Test-Path $StopPath)) {
        Start-Sleep -Seconds 2

        # If all immediate push attempts failed, keep the watcher alive and
        # retry periodically even when SolidCraft does not save another file.
        if ($pushRetryAt -and (Get-Date) -ge $pushRetryAt) {
            Write-Log "Retrying GitHub push to $remoteName/$branch"
            $retryPush = Get-Git $repo @('push',$remoteName,$branch)
            if ($retryPush.ExitCode -eq 0) {
                Write-Log "Push successful on background retry: $remoteName/$branch"
                $pushRetryAt = $null
            } else {
                Write-Log "Background push retry failed (exit $($retryPush.ExitCode)): $($retryPush.Output)"
                $pushRetryAt = (Get-Date).AddSeconds(60)
            }
        }

        $snapshot = Get-DesignSnapshot $repo
        if ($snapshot -ne $lastSnapshot) {
            $lastSnapshot = $snapshot
            $pendingSince = Get-Date
            Write-Log 'SolidCraft file change detected; waiting for save activity to settle.'
        }
        if ($pendingSince -and ((Get-Date) - $pendingSince).TotalSeconds -ge 5) {
            $pendingSince = $null
            $status = Get-DesignStatus $repo
            if ($status) {
                $staged = Get-Git $repo @('diff','--cached','--quiet')
                if ($staged.ExitCode -eq 1) {
                    Write-Log 'Skipped automatic commit because unrelated changes are already staged. Commit or unstage them first.'
                } elseif ($staged.ExitCode -gt 1) {
                    Write-Log "Could not inspect staged changes: $($staged.Output)"
                } else {
                    $paths = @(Get-DesignPaths $repo)
                    if ($paths.Count -gt 0) {
                        $addArgs = @('add','-A','--') + $paths
                        $add = Get-Git $repo $addArgs
                        if ($add.ExitCode -ne 0) { Write-Log "Staging failed: $($add.Output)" }
                        else {
                            $commit = Get-Git $repo @('commit','-m',('Update SolidCraft design - ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')))
                            if ($commit.ExitCode -eq 0) {
                                Write-Log 'Committed SolidCraft design change.'
                                $pushed = $false
                                for ($attempt = 1; $attempt -le 5 -and !$pushed; $attempt++) {
                                    Write-Log "Pushing commit to GitHub ($remoteName/$branch), attempt $attempt of 5."
                                    $push = Get-Git $repo @('push',$remoteName,$branch)
                                    if ($push.ExitCode -eq 0) {
                                        Write-Log "Push successful: $remoteName/$branch"
                                        $pushRetryAt = $null
                                        $pushed = $true
                                    } else {
                                        Write-Log "Push attempt $attempt failed (exit $($push.ExitCode)); local commit is safe. $($push.Output)"
                                        if (Test-Path $StopPath) {
                                            Write-Log 'Stop requested; leaving the failed push queued locally.'
                                            break
                                        }
                                        if ($attempt -lt 5) { Start-Sleep -Seconds ([Math]::Min(60,5 * $attempt)) }
                                    }
                                }
                                if (!$pushed) { $pushRetryAt = (Get-Date).AddSeconds(30) }
                            } elseif ($commit.Output -match 'nothing to commit') {
                                Write-Log 'No SolidCraft changes to commit.'
                            } else { Write-Log "Commit failed: $($commit.Output)" }
                        }
                    }
                }
            }
        }
    }
    Write-Log 'Auto-push stopped.'
} catch {
    Write-Log "ERROR: $($_.Exception.Message)"
    if (!$NoPrompt) { Read-Host 'Press Enter to close' | Out-Null }
    exit 1
}
