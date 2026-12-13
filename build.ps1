# OneSClusterConsole build and publish script (.NET 10 / C# 14)
param (
    [string]$Configuration = "Release",
    [string]$OutputDir = "$PSScriptRoot\publish",
    [switch]$SkipTests,
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host " Building OneSClusterConsole (.NET 10 / C# 14)" -ForegroundColor Cyan
Write-Host "==========================================" -ForegroundColor Cyan

Write-Host "`n[1/4] Restoring NuGet packages..." -ForegroundColor Yellow
dotnet restore "$PSScriptRoot\OneSClusterConsole.slnx" --verbosity minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "`n[2/4] Compiling solution ($Configuration)..." -ForegroundColor Yellow
dotnet build "$PSScriptRoot\OneSClusterConsole.slnx" -c $Configuration --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not $SkipTests) {
    Write-Host "`n[3/4] Running unit tests..." -ForegroundColor Yellow
    dotnet test "$PSScriptRoot\tests\OneSClusterConsole.Tests\OneSClusterConsole.Tests.csproj" -c $Configuration --no-build --logger "console;verbosity=normal"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} else {
    Write-Host "`n[3/4] Skipping tests." -ForegroundColor DarkGray
}

Write-Host "`n[4/4] Publishing Web Windows Service..." -ForegroundColor Yellow

$webPublishDir = Join-Path $OutputDir "Web"
if (-not (Test-Path $webPublishDir)) { New-Item -ItemType Directory -Path $webPublishDir -Force | Out-Null }

$webArgs = @("publish", "$PSScriptRoot\src\OneSClusterConsole.Web\OneSClusterConsole.Web.csproj", "-c", $Configuration, "-o", $webPublishDir)
if ($SelfContained) {
    $webArgs += "-r", "win-x64", "--self-contained", "true", "-p:PublishSingleFile=true"
} else {
    $webArgs += "--no-build"
}

# The published appsettings.json holds the real default password: keep it, the repository copy has it empty.
$publishedSettings = Join-Path $webPublishDir "appsettings.json"
$savedSettings = $null
if (Test-Path $publishedSettings) {
    try {
        $savedSettings = [System.IO.File]::ReadAllBytes($publishedSettings)
    } catch [System.UnauthorizedAccessException] {
        Write-Error "No access to $publishedSettings (INSTALL_SERVICE.ps1 restricts it to administrators): run build.ps1 as administrator."
        exit 1
    }
}

Write-Host "  -> Publishing OneSClusterConsole.Web to $webPublishDir..." -ForegroundColor DarkGray
dotnet @webArgs
$publishExit = $LASTEXITCODE
if ($null -ne $savedSettings) {
    [System.IO.File]::WriteAllBytes($publishedSettings, $savedSettings)
    Write-Host "  -> Kept existing appsettings.json (compare with src\OneSClusterConsole.Web\appsettings.json for new keys)." -ForegroundColor DarkGray
}
if ($publishExit -ne 0) { exit $publishExit }

# data (servers, encrypted credentials, key ring, audit) and logs from a local run must never be shipped:
# the key ring is bound to the machine/account and credentials would be useless or leak elsewhere.
$serviceRunsHere = $false
$svc = Get-CimInstance -ClassName Win32_Service -Filter "Name='OneSClusterConsole'" -ErrorAction SilentlyContinue
if ($svc -and $svc.PathName) {
    $servicePath = $svc.PathName.Trim('"')
    $publishFull = (Resolve-Path $webPublishDir).Path.TrimEnd('\') + '\'
    $serviceRunsHere = $servicePath.StartsWith($publishFull, [StringComparison]::OrdinalIgnoreCase)
}

if ($serviceRunsHere) {
    Write-Host "  -> Service OneSClusterConsole runs from $webPublishDir, keeping data and logs." -ForegroundColor DarkGray
} else {
    $runtimeItems = @("servers.json", "discovery-excluded.json", "credentials", "keys", "audit")
    foreach ($item in $runtimeItems) {
        $p = Join-Path $webPublishDir "data\$item"
        if (Test-Path $p) {
            Remove-Item -Path $p -Recurse -Force
            Write-Host "  -> Removed local runtime artifact: $p" -ForegroundColor DarkGray
        }
    }
    $logsPath = Join-Path $webPublishDir "logs"
    if (Test-Path $logsPath) {
        Remove-Item -Path $logsPath -Recurse -Force
        Write-Host "  -> Removed local runtime artifact: $logsPath" -ForegroundColor DarkGray
    }
}

# Гарантируем наличие CSV каталога хранилищ в опубликованной версии
$pubRepoDir = Join-Path $webPublishDir "data\repositories"
if (-not (Test-Path $pubRepoDir)) { New-Item -ItemType Directory -Path $pubRepoDir -Force | Out-Null }
$srcRepoCsv = Join-Path $PSScriptRoot "src\OneSClusterConsole.Web\data\repositories\repo-addresses-TEST-S-1C-REP.csv"
if (Test-Path $srcRepoCsv) {
    Copy-Item $srcRepoCsv (Join-Path $pubRepoDir "repo-addresses-TEST-S-1C-REP.csv") -Force
    Write-Host "  -> Shipped repositories CSV to $pubRepoDir" -ForegroundColor DarkGray
}

Write-Host "`n==========================================" -ForegroundColor Green
Write-Host " Build and publish completed successfully!" -ForegroundColor Green
Write-Host " Service & Web Directory: $webPublishDir" -ForegroundColor Green
Write-Host "==========================================" -ForegroundColor Green
