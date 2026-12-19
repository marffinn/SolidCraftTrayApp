$ErrorActionPreference = 'Stop'

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repositoryRoot 'SolidCraftTrayApp\SolidCraftTrayApp.csproj'
$publishDirectory = Join-Path $repositoryRoot 'artifacts\publish\win-x64'
$installerDirectory = Join-Path $repositoryRoot 'artifacts\installer'
$definition = Join-Path $PSScriptRoot 'SolidCraftTrayApp.iss'
$projectXml = [xml](Get-Content -LiteralPath $project -Raw)
$versionNode = $projectXml.SelectSingleNode('/Project/PropertyGroup/Version')
if (-not $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
    throw 'The application version is missing from SolidCraftTrayApp.csproj.'
}
$appVersion = $versionNode.InnerText.Trim()

$compiler = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
if ($compiler) {
	$compilerPath = $compiler.Source
}
else {
	$compilerPath = @(
		'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
		'C:\Program Files\Inno Setup 6\ISCC.exe',
		(Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
	) | Where-Object { Test-Path $_ } | Select-Object -First 1
}

if (-not $compilerPath) {
	throw 'Inno Setup 6 was not found. Install it from https://jrsoftware.org/isinfo.php, then run this script again.'
}

New-Item -ItemType Directory -Force -Path $publishDirectory, $installerDirectory | Out-Null
& dotnet publish $project --configuration Release --runtime win-x64 --self-contained true --output $publishDirectory -p:PublishSingleFile=false
if ($LASTEXITCODE -ne 0) {
	throw "dotnet publish failed with exit code $LASTEXITCODE."
}

& $compilerPath "/DMyAppVersion=$appVersion" $definition
if ($LASTEXITCODE -ne 0) {
	throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
}

Write-Host "Installer created: $(Join-Path $installerDirectory "SolidCraftAutoSync-Setup-$appVersion.exe")"
