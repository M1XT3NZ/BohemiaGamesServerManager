<#
.SYNOPSIS
    Updates an installed Bohemia Server Manager (Windows service) in place, with backup and automatic rollback.
    Also runs the in-app "Update now" button through a SYSTEM scheduled task.

.DESCRIPTION
    Update flow:
      1. Get a new build: build a branch from GitHub (default: master) or download a GitHub release zip.
      2. Stop the service and back up the app folder, including Data\ (database, DataProtection keys).
      3. Mirror the new build over the app folder, keeping Data\, logs\ and appsettings.Production.json.
      4. Start the service and wait until it answers HTTP. If it does not, restore the backup and start the
         previous version again.

    In-app updates:
      The web app runs as a low-privilege service account and cannot replace its own files. Its Updates page
      only writes <InstallRoot>\updates\requests\request.json. A scheduled task running as SYSTEM calls this
      script with -ProcessRequest every minute; it validates the request and performs the update. Progress
      goes to <InstallRoot>\updates\status.json, which the Updates page shows.

    Set it up once from an elevated PowerShell (copies this script to <InstallRoot>\updater, secures the
    folders, registers the task):
        powershell -ExecutionPolicy Bypass -File .\Update-BSM.ps1 -Install

    Manual use (elevated):
        powershell -ExecutionPolicy Bypass -File C:\bsm\updater\Update-BSM.ps1
        powershell -ExecutionPolicy Bypass -File C:\bsm\updater\Update-BSM.ps1 -Source Release [-Tag v0.1.0]
        powershell -ExecutionPolicy Bypass -File C:\bsm\updater\Update-BSM.ps1 -Rollback

    Building from source needs the .NET 10 SDK. When none is found the script installs a private copy into
    <InstallRoot>\tools\dotnet (nothing system-wide is changed).
#>
[CmdletBinding(DefaultParameterSetName = 'Update')]
param(
    [Parameter(ParameterSetName = 'Update')]
    [ValidateSet('Branch', 'Release')]
    [string]$Source = 'Branch',
    [Parameter(ParameterSetName = 'Update')]
    [string]$Tag,
    [Parameter(ParameterSetName = 'Update')]
    [switch]$Force,
    [Parameter(ParameterSetName = 'Rollback', Mandatory)]
    [switch]$Rollback,
    [Parameter(ParameterSetName = 'ProcessRequest', Mandatory)]
    [switch]$ProcessRequest,
    [Parameter(ParameterSetName = 'Install', Mandatory)]
    [switch]$Install,
    [Parameter(ParameterSetName = 'Uninstall', Mandatory)]
    [switch]$Uninstall,

    [string]$Branch = 'master',
    [string]$Repository = 'M1XT3NZ/BohemiaGamesServerManager',
    [string]$InstallRoot = 'C:\bsm',
    [string]$ServiceName = 'BohemiaServerManager',
    [string]$HealthUrl = 'http://127.0.0.1:5000/',
    [int]$HealthTimeoutSeconds = 90,
    [int]$KeepBackups = 5,
    [string]$TaskName = 'Bohemia Server Manager Updater'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.Net.Http

$AppDir = Join-Path $InstallRoot 'app'
$UpdaterDir = Join-Path $InstallRoot 'updater'
$WorkDir = Join-Path $InstallRoot 'updates'
$RequestDir = Join-Path $WorkDir 'requests'
$RequestFile = Join-Path $RequestDir 'request.json'
$LogDir = Join-Path $WorkDir 'logs'
$BackupDir = Join-Path $InstallRoot 'backups'
$ToolsDir = Join-Path $InstallRoot 'tools'
$SourceDir = Join-Path $WorkDir 'src'
$StateFile = Join-Path $WorkDir 'deployed.json'
$StatusFile = Join-Path $WorkDir 'status.json'
$UpdaterInfoFile = Join-Path $WorkDir 'updater.json'
$Stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$Staging = Join-Path $WorkDir "staging-$Stamp"
# Never overwritten or purged by a deploy.
$KeepDirs = @('Data', 'logs')
$KeepFiles = @('appsettings.Production.json')

function Write-Step([string]$Message) { Write-Host "==> $Message" -ForegroundColor Cyan }

function Assert-Admin {
    $principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run this script elevated (Administrator) or as SYSTEM.'
    }
}

function Write-JsonFile([string]$Path, $Value) {
    $temp = "$Path.tmp"
    $Value | ConvertTo-Json -Depth 4 | Set-Content $temp -Encoding UTF8
    Move-Item $temp $Path -Force
}

function Set-Status([string]$State, [string]$Message, [hashtable]$Extra = @{}) {
    $status = [ordered]@{ State = $State; Message = $Message; UpdatedAt = (Get-Date).ToString('o') }
    foreach ($key in $Extra.Keys) { $status[$key] = $Extra[$key] }
    Write-JsonFile $StatusFile $status
}

# Output goes to the console/transcript, never into the caller's return value.
function Invoke-Native([string]$File, [string[]]$Arguments) {
    & $File @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path $File -Leaf) $($Arguments -join ' ') failed with exit code $LASTEXITCODE." }
}

# robocopy exit codes 0-7 are success, 8+ are failures.
function Invoke-Mirror([string]$From, [string]$To, [string[]]$ExcludeDirs = @(), [string[]]$ExcludeFiles = @()) {
    $robocopyArgs = @($From, $To, '/MIR', '/R:2', '/W:2', '/NFL', '/NDL', '/NJH', '/NJS', '/NP')
    if ($ExcludeDirs.Count) { $robocopyArgs += '/XD'; $robocopyArgs += ($ExcludeDirs | ForEach-Object { Join-Path $To $_ }) }
    if ($ExcludeFiles.Count) { $robocopyArgs += '/XF'; $robocopyArgs += $ExcludeFiles }
    & robocopy @robocopyArgs | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy $From -> $To failed with exit code $LASTEXITCODE." }
}

function Get-DeployedState {
    if (Test-Path $StateFile) { return Get-Content $StateFile -Raw | ConvertFrom-Json }
    return $null
}

# SYSTEM, Administrators: full control. Users: read. Inheritance from C:\bsm is removed, because it lets any
# user (the service account included) create files that this SYSTEM-run script would then trust.
function Protect-Directory([string]$Path) {
    New-Item -ItemType Directory -Force $Path | Out-Null
    $acl = New-Object Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true, $false)
    $inherit = [Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
    $none = [Security.AccessControl.PropagationFlags]::None
    foreach ($sid in 'S-1-5-18', 'S-1-5-32-544') {
        $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule((New-Object Security.Principal.SecurityIdentifier $sid), 'FullControl', $inherit, $none, 'Allow')))
    }
    $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule((New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-545'), 'ReadAndExecute', $inherit, $none, 'Allow')))
    $acl.SetOwner((New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-544'))
    Set-Acl -Path $Path -AclObject $acl
}

function Get-DotNet {
    foreach ($candidate in @((Join-Path $ToolsDir 'dotnet\dotnet.exe'), 'dotnet')) {
        $cmd = Get-Command $candidate -ErrorAction SilentlyContinue
        if (-not $cmd) { continue }
        $sdks = try { & $cmd.Source --list-sdks } catch { @() }
        if ($sdks | Where-Object { $_ -match '^10\.' }) { return $cmd.Source }
    }

    Write-Step 'No .NET 10 SDK found, installing a private copy into tools\dotnet'
    $target = Join-Path $ToolsDir 'dotnet'
    $installer = Join-Path $WorkDir 'dotnet-install.ps1'
    Invoke-WebRequest 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installer -UseBasicParsing
    & powershell -NoProfile -ExecutionPolicy Bypass -File $installer -Channel 10.0 -InstallDir $target -NoPath | Out-Host
    if ($LASTEXITCODE -ne 0) { throw '.NET SDK installation failed.' }
    Remove-Item $installer -ErrorAction SilentlyContinue
    return (Join-Path $target 'dotnet.exe')
}

function Get-BranchBuild([string]$BranchName) {
    $gitCommand = Get-Command git -ErrorAction SilentlyContinue
    if (-not $gitCommand) { throw 'git is required for -Source Branch.' }
    $git = $gitCommand.Source
    # The checkout may have been created by another account (admin vs SYSTEM).
    $gitSafe = @('-c', "safe.directory=$($SourceDir -replace '\\', '/')")

    if (-not (Test-Path (Join-Path $SourceDir '.git'))) {
        Write-Step "Cloning $Repository"
        Invoke-Native $git @('clone', '--quiet', "https://github.com/$Repository.git", $SourceDir)
    }

    Write-Step "Fetching $BranchName"
    Invoke-Native $git ($gitSafe + @('-C', $SourceDir, 'fetch', '--quiet', 'origin', $BranchName))
    Invoke-Native $git ($gitSafe + @('-C', $SourceDir, 'reset', '--quiet', '--hard', 'FETCH_HEAD'))
    Invoke-Native $git ($gitSafe + @('-C', $SourceDir, 'clean', '--quiet', '-fdx'))
    $commit = (& $git @gitSafe -C $SourceDir rev-parse HEAD).Trim()
    $subject = (& $git @gitSafe -C $SourceDir log -1 --format=%s).Trim()
    $version = "$BranchName@$($commit.Substring(0, 7))"

    $deployed = Get-DeployedState
    if (-not $Force -and $deployed -and $deployed.Version -eq $version) {
        return [pscustomobject]@{ Version = $version; Commit = $commit; Description = $subject; UpToDate = $true }
    }

    $dotnet = Get-DotNet
    Write-Step "Publishing $version ($subject)"
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    Invoke-Native $dotnet @(
        'publish', (Join-Path $SourceDir 'src\BohemiaServerManager.Web\BohemiaServerManager.Web.csproj'),
        '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-o', $Staging, '-nologo', '-v', 'minimal',
        "-p:SourceRevisionId=$commit")
    return [pscustomobject]@{ Version = $version; Commit = $commit; Description = $subject; UpToDate = $false }
}

function Get-ReleaseBuild([string]$ReleaseTag) {
    $api = if ($ReleaseTag) { "https://api.github.com/repos/$Repository/releases/tags/$ReleaseTag" } else { "https://api.github.com/repos/$Repository/releases/latest" }
    $release = Invoke-RestMethod $api -Headers @{ 'User-Agent' = 'bsm-updater' }
    $version = "release@$($release.tag_name)"

    $deployed = Get-DeployedState
    if (-not $Force -and $deployed -and $deployed.Version -eq $version) {
        return [pscustomobject]@{ Version = $version; Commit = $null; Description = $release.name; UpToDate = $true }
    }

    $asset = $release.assets | Where-Object { $_.name -like '*win-x64*.zip' } | Select-Object -First 1
    if (-not $asset) { throw "Release $($release.tag_name) has no win-x64 zip asset." }

    Write-Step "Downloading $($asset.name)"
    $zip = Join-Path $WorkDir $asset.name
    Invoke-WebRequest $asset.browser_download_url -OutFile $zip -UseBasicParsing -Headers @{ 'User-Agent' = 'bsm-updater' }
    Expand-Archive $zip -DestinationPath $Staging -Force
    Remove-Item $zip

    # Accept a zip that wraps everything in a single top-level folder.
    $exe = Get-ChildItem $Staging -Recurse -Filter 'BohemiaServerManager.Web.exe' | Select-Object -First 1
    if ($exe -and $exe.DirectoryName -ne $Staging) {
        $flat = "$Staging-flat"
        Move-Item $exe.DirectoryName $flat
        Remove-Item $Staging -Recurse -Force
        Move-Item $flat $Staging
    }

    return [pscustomobject]@{ Version = $version; Commit = $null; Description = $release.name; UpToDate = $false }
}

function Stop-Manager {
    $service = Get-Service $ServiceName
    if ($service.Status -ne 'Stopped') {
        Write-Step "Stopping service $ServiceName"
        Stop-Service $ServiceName -Force
        $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
    }

    # Make sure the exe released its file locks.
    $exe = Join-Path $AppDir 'BohemiaServerManager.Web.exe'
    Get-CimInstance Win32_Process -Filter "Name='BohemiaServerManager.Web.exe'" |
        Where-Object { $_.ExecutablePath -eq $exe } |
        ForEach-Object { Wait-Process -Id $_.ProcessId -Timeout 30 -ErrorAction SilentlyContinue }
}

function Start-Manager {
    Write-Step "Starting service $ServiceName"
    Start-Service $ServiceName
    $deadline = (Get-Date).AddSeconds($HealthTimeoutSeconds)
    $handler = New-Object System.Net.Http.HttpClientHandler
    $handler.AllowAutoRedirect = $false
    $client = New-Object System.Net.Http.HttpClient($handler)
    $client.Timeout = [TimeSpan]::FromSeconds(10)
    try {
        while ((Get-Date) -lt $deadline) {
            if ((Get-Service $ServiceName).Status -eq 'Stopped') { return $false }
            try {
                $response = $client.GetAsync($HealthUrl).GetAwaiter().GetResult()
                if ([int]$response.StatusCode -lt 500) {
                    Write-Host "    $HealthUrl answered $([int]$response.StatusCode)"
                    return $true
                }
            } catch { }
            Start-Sleep -Seconds 3
        }
        return $false
    } finally {
        $client.Dispose()
    }
}

function Restore-Backup([string]$Backup) {
    Write-Step "Restoring backup $Backup"
    Stop-Manager
    Invoke-Mirror $Backup $AppDir -ExcludeDirs @('logs') -ExcludeFiles @('.deployed.json')
}

function Invoke-Update([string]$UpdateSource, [string]$BranchName, [string]$ReleaseTag, [string]$RequestedBy) {
    if (-not (Test-Path (Join-Path $AppDir 'BohemiaServerManager.Web.exe'))) { throw "No installation found in $AppDir." }
    $statusExtra = @{ Source = $UpdateSource; RequestedBy = $RequestedBy; LogFile = $script:Transcript }

    Set-Status 'Running' 'Preparing the new build.' $statusExtra
    $build = if ($UpdateSource -eq 'Release') { Get-ReleaseBuild $ReleaseTag } else { Get-BranchBuild $BranchName }
    $statusExtra.Version = $build.Version
    if ($build.UpToDate) {
        Set-Status 'Succeeded' "Already running $($build.Version)." $statusExtra
        Write-Host "Already running $($build.Version). Use -Force to redeploy." -ForegroundColor Green
        return
    }
    if (-not (Test-Path (Join-Path $Staging 'BohemiaServerManager.Web.exe'))) { throw 'The new build has no BohemiaServerManager.Web.exe.' }

    Set-Status 'Running' "Installing $($build.Version). The web interface restarts in a moment." $statusExtra
    Stop-Manager

    $backup = Join-Path $BackupDir "app-$Stamp"
    Write-Step "Backing up app (including Data) to $backup"
    Invoke-Mirror $AppDir $backup -ExcludeDirs @('logs')
    if (Test-Path $StateFile) { Copy-Item $StateFile (Join-Path $backup '.deployed.json') }

    Write-Step "Deploying $($build.Version)"
    try {
        Invoke-Mirror $Staging $AppDir -ExcludeDirs $KeepDirs -ExcludeFiles $KeepFiles
    } catch {
        Restore-Backup $backup
        [void](Start-Manager)
        throw
    }

    if (-not (Start-Manager)) {
        Write-Warning 'The new version did not become healthy. Rolling back.'
        Restore-Backup $backup
        if (Start-Manager) { throw "Update to $($build.Version) failed; the previous version was restored and is running." }
        throw "Update failed AND the restored version did not start. Backup: $backup"
    }

    Write-JsonFile $StateFile ([ordered]@{
        Version     = $build.Version
        Commit      = $build.Commit
        Description = $build.Description
        DeployedAt  = (Get-Date).ToString('o')
        Backup      = $backup
    })

    # Keep the installed updater in step with the code it deploys.
    $newScript = Join-Path $SourceDir 'deploy\windows\Update-BSM.ps1'
    if ($UpdateSource -eq 'Branch' -and (Test-Path $newScript) -and (Test-Path $UpdaterDir)) {
        Copy-Item $newScript (Join-Path $UpdaterDir 'Update-BSM.ps1') -Force
    }

    Get-ChildItem $BackupDir -Directory -Filter 'app-*' | Sort-Object Name -Descending |
        Select-Object -Skip $KeepBackups | Remove-Item -Recurse -Force
    Set-Status 'Succeeded' "Updated to $($build.Version): $($build.Description)" $statusExtra
    Write-Host "Updated to $($build.Version): $($build.Description)" -ForegroundColor Green
}

# Reads the request the web app left. It is untrusted input: only whitelisted values are used.
function Read-UpdateRequest {
    $raw = Get-Content $RequestFile -Raw
    Remove-Item $RequestFile -Force
    $request = $raw | ConvertFrom-Json
    $requestSource = [string]$request.Source
    if ($requestSource -notin @('Branch', 'Release')) { throw "Invalid update source '$requestSource'." }
    $requestTag = [string]$request.Tag
    if ($requestTag -and $requestTag -notmatch '^[A-Za-z0-9._-]{1,64}$') { throw 'Invalid release tag.' }
    $requestedBy = ([string]$request.RequestedBy) -replace '[^\w@.\- ]', ''
    if ($requestedBy.Length -gt 100) { $requestedBy = $requestedBy.Substring(0, 100) }
    return [pscustomobject]@{ Source = $requestSource; Tag = $requestTag; RequestedBy = $requestedBy }
}

function Install-Updater {
    $serviceSid = "NT SERVICE\$ServiceName"
    Write-Step 'Securing updater folders'
    foreach ($dir in $UpdaterDir, $WorkDir, $BackupDir, $ToolsDir) { Protect-Directory $dir }
    New-Item -ItemType Directory -Force $LogDir | Out-Null

    # The only place the web app may write: requests\ (create/replace request.json).
    New-Item -ItemType Directory -Force $RequestDir | Out-Null
    $acl = Get-Acl $RequestDir
    $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($serviceSid, 'Modify', 'ContainerInherit, ObjectInherit', 'None', 'Allow')))
    Set-Acl $RequestDir $acl

    Copy-Item $PSCommandPath (Join-Path $UpdaterDir 'Update-BSM.ps1') -Force

    Write-Step "Registering scheduled task '$TaskName' (SYSTEM, every minute)"
    $script = Join-Path $UpdaterDir 'Update-BSM.ps1'
    $taskArgs = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$script`" -ProcessRequest -InstallRoot `"$InstallRoot`" -ServiceName `"$ServiceName`" -Repository `"$Repository`" -Branch `"$Branch`" -HealthUrl `"$HealthUrl`""
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument $taskArgs
    $trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).Date -RepetitionInterval (New-TimeSpan -Minutes 1)
    $principal = New-ScheduledTaskPrincipal -UserId 'S-1-5-18' -LogonType ServiceAccount -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Hours 1) -StartWhenAvailable
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null

    Write-JsonFile $UpdaterInfoFile ([ordered]@{
        TaskName    = $TaskName
        Repository  = $Repository
        Branch      = $Branch
        InstalledAt = (Get-Date).ToString('o')
    })
    if (-not (Test-Path $StatusFile)) { Set-Status 'Idle' 'Updater installed.' }
    Write-Host "Updater installed. The Updates page in Bohemia Server Manager can now start updates." -ForegroundColor Green
}

function Uninstall-Updater {
    Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue
    Remove-Item $UpdaterInfoFile, $RequestFile -ErrorAction SilentlyContinue
    Write-Host "Scheduled task removed. Backups and logs were kept." -ForegroundColor Green
}

Assert-Admin

# The task fires every minute: leave quietly unless there is work.
if ($ProcessRequest -and -not (Test-Path $RequestFile)) { return }

New-Item -ItemType Directory -Force $WorkDir, $LogDir, $BackupDir | Out-Null
$script:Transcript = Join-Path $LogDir "update-$Stamp.log"
Start-Transcript -Path $script:Transcript | Out-Null
$lock = $null
try {
    $lock = [System.IO.File]::Open((Join-Path $WorkDir 'update.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
} catch {
    Stop-Transcript | Out-Null
    if ($ProcessRequest) { return }
    throw 'Another update is already running.'
}

try {
    switch ($PSCmdlet.ParameterSetName) {
        'Install' { Install-Updater }
        'Uninstall' { Uninstall-Updater }
        'Rollback' {
            $latest = Get-ChildItem $BackupDir -Directory -Filter 'app-*' | Sort-Object Name -Descending | Select-Object -First 1
            if (-not $latest) { throw "No backups in $BackupDir." }
            Set-Status 'Running' "Rolling back to $($latest.Name)."
            Restore-Backup $latest.FullName
            if (-not (Start-Manager)) { throw 'Service did not come back after the rollback. Check the logs in app\logs.' }
            $previous = Join-Path $latest.FullName '.deployed.json'
            if (Test-Path $previous) { Copy-Item $previous $StateFile -Force } else { Remove-Item $StateFile -ErrorAction SilentlyContinue }
            Set-Status 'Succeeded' "Rolled back to $($latest.Name)."
            Write-Host "Rolled back to $($latest.Name)." -ForegroundColor Green
        }
        'ProcessRequest' {
            try {
                $request = Read-UpdateRequest
            } catch {
                Set-Status 'Failed' "Rejected update request: $($_.Exception.Message)"
                throw
            }
            Invoke-Update $request.Source $Branch $request.Tag $request.RequestedBy
        }
        default { Invoke-Update $Source $Branch $Tag $env:USERNAME }
    }
}
catch {
    if ($PSCmdlet.ParameterSetName -notin @('Install', 'Uninstall')) {
        Set-Status 'Failed' $_.Exception.Message @{ LogFile = $script:Transcript }
    }
    throw
}
finally {
    if (Test-Path $Staging) { Remove-Item $Staging -Recurse -Force -ErrorAction SilentlyContinue }
    if ($lock) { $lock.Dispose() }
    Stop-Transcript | Out-Null
}
