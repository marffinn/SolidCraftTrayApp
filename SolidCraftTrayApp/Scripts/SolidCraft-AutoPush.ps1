[CmdletBinding()]
param(
    [switch]$NoPrompt,
    [string]$ConfigPath = (Join-Path $env:APPDATA 'SolidCraftAutoPush\settings.json')
)

$ErrorActionPreference = 'Stop'
$AppDir = Split-Path -Parent $ConfigPath
$LogPath = Join-Path $AppDir 'autopush.log'
$StopPath = Join-Path $AppDir 'stop.requested'
$PullAvailablePath = Join-Path $AppDir 'pull.available.json'
$PullResponsePath = Join-Path $AppDir 'pull.response.json'
$StableSeconds = 10
$RemoteCheckSeconds = 60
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
    Remove-Item -LiteralPath $PullAvailablePath,$PullResponsePath -Force -ErrorAction SilentlyContinue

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

    function Get-RepositoryPaths([string]$Path) {
        $r = Get-Git $Path @('ls-files','--cached','--others','--exclude-standard','-z')
        if ($r.ExitCode -ne 0) { throw "Could not enumerate Git files: $($r.Output)" }
        # Include every tracked and non-ignored untracked file in the repository.
        # Git's exclude-standard handling respects .gitignore and global excludes.
        # Return each path as an individual pipeline item; do not wrap the array.
        $paths = @($r.Output -split "`0" | Where-Object { $_ })
        return $paths
    }
    function Get-RepositorySnapshot([string]$Path) {
        $items = @(Get-RepositoryPaths $Path)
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
    function Get-RepositoryStatus([string]$Path) {
        # Inspect the complete working tree, not just the paths currently
        # returned by ls-files (which may omit unusual or newly-created paths).
        $r = Get-Git $Path @('status','--porcelain','--untracked-files=all')
        if ($r.ExitCode -ne 0) { throw "Git status failed: $($r.Output)" }
        return $r.Output.Trim()
    }

    function Test-RepositoryFilesUnlocked([string]$Path) {
        foreach ($relative in @(Get-RepositoryPaths $Path)) {
            $full = Join-Path $Path $relative
            if (!(Test-Path -LiteralPath $full -PathType Leaf)) { continue }
            $stream = $null
            try {
                $stream = [System.IO.File]::Open($full,[System.IO.FileMode]::Open,[System.IO.FileAccess]::Read,[System.IO.FileShare]::None)
            }
            catch [System.IO.IOException] { return $false }
            catch [System.UnauthorizedAccessException] { return $false }
            finally { if ($stream) { $stream.Dispose() } }
        }
        return $true
    }

    function Test-RepositoryIdle([string]$Path,[datetime]$LastChangeAt,[string]$KnownSnapshot) {
        if (((Get-Date) - $LastChangeAt).TotalSeconds -lt $StableSeconds) { return $false }
        if ((Get-RepositorySnapshot $Path) -ne $KnownSnapshot) { return $false }
        $status = Get-RepositoryStatus $Path
        if (![string]::IsNullOrWhiteSpace($status)) { return $false }
        return Test-RepositoryFilesUnlocked $Path
    }

    function Invoke-RepositoryPush([string]$Path,[string]$Remote,[string]$Branch) {
        if (-not (Test-RepositoryIdle $Path $script:lastRepositoryChangeAt $script:lastSnapshot)) {
            Write-Log 'Push deferred until repository files are stable, unlocked, and clean.'
            return $false
        }

        Write-Log "Pushing local commits to $Remote/$Branch..."
        $push = Get-Git $Path @('push',$Remote,$Branch)
        if ($push.ExitCode -eq 0) {
            Write-Log "Push successful: $Remote/$Branch"
            return $true
        }

        Write-Log "Push failed (exit $($push.ExitCode)); local commits were not overwritten. $($push.Output)"
        return $false
    }

    function Write-PullAvailable([string]$RemoteHead,[int]$IncomingCount) {
        $signal = [pscustomobject]@{
            RemoteHead = $RemoteHead
            IncomingCount = $IncomingCount
            RemoteName = $remoteName
            Branch = $branch
        }
        $temporaryPath = $PullAvailablePath + '.tmp'
        $signal | ConvertTo-Json | Set-Content -LiteralPath $temporaryPath -Encoding UTF8
        Move-Item -LiteralPath $temporaryPath -Destination $PullAvailablePath -Force
    }

    function Invoke-RemoteCheck([string]$Path,[string]$Remote,[string]$Branch) {
        $fetch = Get-Git $Path @('fetch','--prune',$Remote,("+refs/heads/${Branch}:refs/remotes/${Remote}/${Branch}"))
        if ($fetch.ExitCode -ne 0) {
            Write-Log "GitHub check failed (exit $($fetch.ExitCode)): $($fetch.Output)"
            return $false
        }

        $remoteRef = "$Remote/$Branch"
        $head = Get-Git $Path @('rev-parse','--verify',$remoteRef)
        if ($head.ExitCode -ne 0) {
            Write-Log "Remote branch '$remoteRef' was not found. Check the branch and GitHub remote."
            return $false
        }
        $counts = Get-Git $Path @('rev-list','--left-right','--count',"HEAD...$remoteRef")
        if ($counts.ExitCode -ne 0) {
            Write-Log "Could not compare local and remote history: $($counts.Output)"
            return $false
        }
        $parts = @($counts.Output.Trim() -split '\s+')
        if ($parts.Count -lt 2) { throw "Unexpected Git history comparison result: $($counts.Output)" }
        $incomingCount = [int]$parts[1]
        if ($incomingCount -eq 0) {
            if ($script:pendingPullHead) {
                Remove-Item -LiteralPath $PullAvailablePath -Force -ErrorAction SilentlyContinue
                $script:pendingPullHead = $null
            }
            Write-Log 'GitHub check complete; no incoming commits.'
            return $true
        }

        if ($head.Output.Trim() -ne $script:pendingPullHead -and $head.Output.Trim() -ne $script:declinedPullHead) {
            $script:pendingPullHead = $head.Output.Trim()
            Write-PullAvailable $script:pendingPullHead $incomingCount
            Write-Log "Remote updates available: $incomingCount commit(s). Waiting for your approval before pulling."
        }
        return $true
    }

    function Invoke-ApprovedPull([string]$Path,[string]$Remote,[string]$Branch,[string]$RemoteHead) {
        $fetch = Get-Git $Path @('fetch',$Remote,("+refs/heads/${Branch}:refs/remotes/${Remote}/${Branch}"))
        if ($fetch.ExitCode -ne 0) {
            Write-Log "Could not verify approved GitHub updates: $($fetch.Output)"
            return 'retry'
        }
        $remoteRef = "$Remote/$Branch"
        $currentRemoteHead = Get-Git $Path @('rev-parse','--verify',$remoteRef)
        if ($currentRemoteHead.ExitCode -ne 0) {
            Write-Log "Remote branch '$remoteRef' could not be verified. No pull was performed."
            return 'retry'
        }
        if ($currentRemoteHead.Output.Trim() -ne $RemoteHead) {
            $counts = Get-Git $Path @('rev-list','--left-right','--count',"HEAD...$remoteRef")
            $parts = @($counts.Output.Trim() -split '\s+')
            $script:pendingPullHead = $currentRemoteHead.Output.Trim()
            Write-PullAvailable $script:pendingPullHead ([int]$parts[1])
            Write-Log 'GitHub changed since your approval. Please review the updated pull request.'
            return 'stale'
        }
        if (-not (Test-RepositoryIdle $Path $script:lastRepositoryChangeAt $script:lastSnapshot)) {
            Write-Log 'Approved pull deferred because repository files are no longer idle.'
            return 'wait'
        }

        Write-Log "Pulling approved updates from $Remote/$Branch..."
        $pull = Get-Git $Path @('merge','--ff-only',$RemoteHead)
        if ($pull.ExitCode -ne 0) {
            Write-Log "Fast-forward pull could not be applied safely; local work was not overwritten. Resolve the branch history manually. $($pull.Output)"
            $script:declinedPullHead = $RemoteHead
            Remove-Item -LiteralPath $PullAvailablePath -Force -ErrorAction SilentlyContinue
            return 'failed'
        }

        Write-Log "Pull successful: received approved updates from $Remote/$Branch."
        Remove-Item -LiteralPath $PullAvailablePath -Force -ErrorAction SilentlyContinue
        $script:pendingPullHead = $null
        $script:declinedPullHead = $null
        $script:lastSnapshot = Get-RepositorySnapshot $Path
        $script:lastRepositoryChangeAt = Get-Date
        return 'pulled'
    }

    $lastSnapshot = Get-RepositorySnapshot $repo
    $lastRepositoryChangeAt = Get-Date
    $pendingSince = $null
    $initialRepoStatus = Get-RepositoryStatus $repo
    if (![string]::IsNullOrWhiteSpace($initialRepoStatus)) {
        $pendingSince = Get-Date
        Write-Log 'Existing local repository changes found; waiting for files to be idle before committing.'
    }
    $pushRetryAt = (Get-Date).AddSeconds(8)
    $nextRemoteCheck = (Get-Date).AddSeconds(8)
    $approvedPullRetryAt = [datetime]::MinValue
    $pendingPullHead = $null
    $declinedPullHead = $null
    Write-Log 'SolidCraft GitHub auto-sync started. Incoming updates are only applied after your approval.'
    Write-Log "Repository: $repo"
    Write-Log "Branch: $branch"
    Write-Log "Remote: $actualUrl"
    Write-Log "Watching all non-ignored files; commits and network sync wait for $StableSeconds seconds of stable, unlocked files."

    while (!(Test-Path $StopPath)) {
        Start-Sleep -Seconds 2

        $snapshot = Get-RepositorySnapshot $repo
        if ($snapshot -ne $lastSnapshot) {
            $lastSnapshot = $snapshot
            $lastRepositoryChangeAt = Get-Date
            $pendingSince = Get-Date
            Write-Log 'Repository file change detected.'
        }

        # Do not commit while any tracked repository file is changing or locked by an editor.
        if ($pendingSince -and ((Get-Date) - $pendingSince).TotalSeconds -ge $StableSeconds) {
            if (-not (Test-RepositoryFilesUnlocked $repo)) {
                continue
            }
            $pendingSince = $null
            $status = Get-RepositoryStatus $repo
            if ($status) {
                $staged = Get-Git $repo @('diff','--cached','--quiet')
                if ($staged.ExitCode -eq 1) {
                    Write-Log 'Skipped automatic commit because unrelated changes are already staged. Commit or unstage them first.'
                } elseif ($staged.ExitCode -gt 1) {
                    Write-Log "Could not inspect staged changes: $($staged.Output)"
                } else {
                    $add = Get-Git $repo @('add','-A','--','.')
                    if ($add.ExitCode -ne 0) { Write-Log "Staging failed: $($add.Output)" }
                    else {
                        $commit = Get-Git $repo @('commit','-m',('Update repository files - ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')))
                        if ($commit.ExitCode -eq 0) {
                            Write-Log 'Committed repository file changes.'
                            Write-Log 'Waiting for the repository to remain idle before pushing.'
                            $pushRetryAt = (Get-Date).AddSeconds(1)
                        } elseif ($commit.Output -match 'nothing to commit') {
                            Write-Log 'No repository changes to commit.'
                        } else { Write-Log "Commit failed: $($commit.Output)" }
                    }
                }
            }
        }

        if ($pushRetryAt -and (Get-Date) -ge $pushRetryAt) {
            if (-not (Test-RepositoryIdle $repo $lastRepositoryChangeAt $lastSnapshot)) {
                Write-Log 'Push deferred until repository files are stable, unlocked, and clean.'
                $pushRetryAt = (Get-Date).AddSeconds(30)
            } elseif (Invoke-RepositoryPush $repo $remoteName $branch) {
                $pushRetryAt = $null
            } else {
                $pushRetryAt = (Get-Date).AddSeconds(30)
            }
        }

        if ((Get-Date) -ge $nextRemoteCheck) {
            if (-not (Test-RepositoryIdle $repo $lastRepositoryChangeAt $lastSnapshot)) {
                Write-Log 'GitHub check deferred until repository files are stable, unlocked, and clean.'
                $nextRemoteCheck = (Get-Date).AddSeconds(15)
            } else {
                Invoke-RemoteCheck $repo $remoteName $branch | Out-Null
                $nextRemoteCheck = (Get-Date).AddSeconds($RemoteCheckSeconds)
            }
        }

        if (Test-Path -LiteralPath $PullResponsePath) {
            try {
                $response = Get-Content -LiteralPath $PullResponsePath -Raw | ConvertFrom-Json
                if ($response.RemoteHead -and $response.RemoteHead -eq $pendingPullHead) {
                    if ($response.Approved -eq $true) {
                        if ((Test-RepositoryIdle $repo $lastRepositoryChangeAt $lastSnapshot) -and (Get-Date) -ge $approvedPullRetryAt) {
                            $pullResult = Invoke-ApprovedPull $repo $remoteName $branch ([string]$response.RemoteHead)
                            if ($pullResult -eq 'pulled') {
                                $pendingSince = $null
                                $pushRetryAt = $null
                                $nextRemoteCheck = (Get-Date).AddSeconds($RemoteCheckSeconds)
                                $approvedPullRetryAt = [datetime]::MinValue
                                Remove-Item -LiteralPath $PullResponsePath -Force -ErrorAction SilentlyContinue
                            } elseif ($pullResult -in @('stale','failed')) {
                                $approvedPullRetryAt = [datetime]::MinValue
                                Remove-Item -LiteralPath $PullResponsePath -Force -ErrorAction SilentlyContinue
                            } else {
                                $approvedPullRetryAt = (Get-Date).AddSeconds(30)
                            }
                        }
                    } else {
                        Write-Log 'Pull declined by user; no remote files were applied.'
                        $declinedPullHead = [string]$response.RemoteHead
                        $pendingPullHead = $null
                        Remove-Item -LiteralPath $PullAvailablePath,$PullResponsePath -Force -ErrorAction SilentlyContinue
                    }
                } else {
                    Remove-Item -LiteralPath $PullResponsePath -Force -ErrorAction SilentlyContinue
                }
            }
            catch {
                Write-Log "Could not read the user's pull response: $($_.Exception.Message)"
                Remove-Item -LiteralPath $PullResponsePath -Force -ErrorAction SilentlyContinue
            }
        }
    }
    Write-Log 'Auto-push stopped.'
} catch {
    Write-Log "ERROR: $($_.Exception.Message)"
    if (!$NoPrompt) { Read-Host 'Press Enter to close' | Out-Null }
    exit 1
}
