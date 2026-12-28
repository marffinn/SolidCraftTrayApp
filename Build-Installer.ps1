$ErrorActionPreference = 'Stop'

$repositoryRoot = $PSScriptRoot
$project = Join-Path $repositoryRoot 'SolidCraftTrayApp\SolidCraftTrayApp.csproj'
$publishDirectory = Join-Path $repositoryRoot 'artifacts\publish\win-x64'
$installerDirectory = Join-Path $repositoryRoot 'artifacts\installer'
$definition = Join-Path $repositoryRoot 'Installer\SolidCraftTrayApp.iss'

if (-not (Test-Path -LiteralPath $project)) {
    throw "Application project not found: $project"
}
if (-not (Test-Path -LiteralPath $definition)) {
    throw "Inno Setup definition not found: $definition"
}

$dotnet = Get-Command 'dotnet' -ErrorAction SilentlyContinue
if (-not $dotnet) {
    throw 'The .NET 8 SDK was not found. Install it, then run this script again.'
}

$compiler = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
if ($compiler) {
    $compilerPath = $compiler.Source
}
else {
    $compilerPath = @(
        'C:\Program Files\Inno Setup 7\ISCC.exe',
        'C:\Program Files (x86)\Inno Setup 7\ISCC.exe',
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe'),
        'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
        'C:\Program Files\Inno Setup 6\ISCC.exe',
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    ) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (-not $compilerPath) {
    throw 'Inno Setup 7 or 6 was not found. Install it from https://jrsoftware.org/isinfo.php, then run this script again.'
}

[xml]$projectXml = Get-Content -LiteralPath $project -Raw
$versionNode = $projectXml.SelectSingleNode('/Project/PropertyGroup/Version')
if (-not $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
    throw 'The application version is missing from SolidCraftTrayApp.csproj.'
}
$appVersion = $versionNode.InnerText.Trim()

New-Item -ItemType Directory -Force -Path $installerDirectory | Out-Null
if (Test-Path -LiteralPath $publishDirectory) {
    Remove-Item -LiteralPath $publishDirectory -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $publishDirectory | Out-Null

& $dotnet.Source publish $project --configuration Release --runtime win-x64 --self-contained true --output $publishDirectory -p:PublishSingleFile=false
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$installerPath = Join-Path $installerDirectory "SolidCraftAutoSync-Setup-$appVersion.exe"
if (Test-Path -LiteralPath $installerPath) {
    Remove-Item -LiteralPath $installerPath -Force
}
& $compilerPath "/DMyAppVersion=$appVersion" $definition
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
}

if (-not (Test-Path -LiteralPath $installerPath)) {
    throw "Inno Setup completed without creating the expected installer: $installerPath"
}
Write-Host "Installer created: $installerPath"
