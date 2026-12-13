# Script to install OneSClusterConsole.Web as a Windows Service
param (
    [string]$ServiceName = "OneSClusterConsole",
    [string]$DisplayName = "1C: Cluster Console",
    [string]$ExePath = "$PSScriptRoot\OneSClusterConsole.Web.exe",
    # Service account: a gMSA ("DOMAIN\svc_1ccc$") or a domain account; LocalSystem when empty.
    # Kerberos sign-in in the browser needs an HTTP/<host> SPN registered for this account.
    [string]$Account = "",
    [switch]$Uninstall,
    [switch]$Start
)

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Error "Administrator privileges are required to manage Windows Services."
    exit 1
}

if ($Uninstall) {
    Write-Host "Stopping and removing service $ServiceName..." -ForegroundColor Yellow
    Stop-Service -Name $ServiceName -ErrorAction SilentlyContinue
    sc.exe delete $ServiceName
    Write-Host "Service $ServiceName removed successfully." -ForegroundColor Green
    exit 0
}

if (-not (Test-Path $ExePath)) {
    $possiblePaths = @(
        "$PSScriptRoot\OneSClusterConsole.Web.exe",
        "$PSScriptRoot\..\..\publish\Web\OneSClusterConsole.Web.exe"
    )
    foreach ($p in $possiblePaths) {
        if (Test-Path $p) { $ExePath = $p; break }
    }
}

if (-not (Test-Path $ExePath)) {
    Write-Error "Executable not found at: $ExePath. Please build the project first (build.ps1)."
    exit 1
}

$fullExePath = (Resolve-Path $ExePath).Path
Write-Host "Registering service $ServiceName..." -ForegroundColor Cyan
Write-Host "Executable path: $fullExePath"

$existingService = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($existingService) {
    Write-Host "Service already exists. Reconfiguring..." -ForegroundColor Yellow
    Stop-Service -Name $ServiceName -ErrorAction SilentlyContinue
    sc.exe config $ServiceName binPath= "`"$fullExePath`"" start= auto
} else {
    New-Service -Name $ServiceName -BinaryPathName "`"$fullExePath`"" -DisplayName $DisplayName -StartupType Automatic -Description "1C:Enterprise cluster administration web console (native RAS protocol)."
}

if ($Account) {
    # Win32_Service.Change instead of sc.exe: the password never appears on a command line
    $service = Get-CimInstance -ClassName Win32_Service -Filter "Name='$ServiceName'"
    if ($Account.EndsWith('$')) {
        $result = $service | Invoke-CimMethod -MethodName Change -Arguments @{ StartName = $Account; StartPassword = "" }
    } else {
        $credential = Get-Credential -UserName $Account -Message "Password for service account $Account"
        $result = $service | Invoke-CimMethod -MethodName Change -Arguments @{ StartName = $Account; StartPassword = $credential.GetNetworkCredential().Password }
    }
    if ($result.ReturnValue -ne 0) {
        Write-Error "Failed to set service account $Account (Win32_Service.Change returned $($result.ReturnValue))."
        exit 1
    }
    Write-Host "Service account set to $Account" -ForegroundColor Cyan
}

# The service account needs write access to the data and logs folders
$appDir = Split-Path $fullExePath -Parent
foreach ($folder in @("data", "logs")) {
    $path = Join-Path $appDir $folder
    if (-not (Test-Path $path)) { New-Item -ItemType Directory -Path $path -Force | Out-Null }
}
# data holds encrypted credentials and key ring: only SYSTEM, Administrators and the service account
$dataDir = Join-Path $appDir "data"
# SIDs instead of names (localized Windows has "Администраторы"); the service account is granted before inheritance is removed.
function Invoke-Icacls {
    param([string[]]$Arguments)
    $output = & icacls.exe @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) {
        Write-Error "icacls $($Arguments -join ' ') failed: $output"
        exit 1
    }
}
if ($Account) {
    Invoke-Icacls @($dataDir, "/grant:r", "${Account}:(OI)(CI)M")
    Invoke-Icacls @((Join-Path $appDir "logs"), "/grant", "${Account}:(OI)(CI)M")
}
Invoke-Icacls @($dataDir, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F")

# appsettings.json holds the default 1C admin password: readable only by SYSTEM, Administrators and the service account
$settings = Join-Path $appDir "appsettings.json"
if (Test-Path $settings) {
    if ($Account) {
        Invoke-Icacls @($settings, "/grant:r", "${Account}:R")
    }
    Invoke-Icacls @($settings, "/inheritance:r", "/grant:r", "*S-1-5-18:F", "*S-1-5-32-544:F")
    $json = Get-Content $settings -Raw -Encoding UTF8
    if ($json -match '"Password"\s*:\s*""') {
        Write-Host "Console:DefaultCredentials:Password in appsettings.json is empty: default 1C credentials are not used." -ForegroundColor Yellow
    }
} else {
    Write-Host "appsettings.json not found in $appDir." -ForegroundColor Yellow
}

# Auto recovery on failure (restart in 60s)
sc.exe failure $ServiceName reset= 86400 actions= restart/60000/restart/60000/restart/60000

Write-Host "Service $ServiceName registered successfully." -ForegroundColor Green

if ($Start) {
    Write-Host "Starting service $ServiceName..." -ForegroundColor Cyan
    Start-Service -Name $ServiceName
    Write-Host "Service $ServiceName started. Web UI available at http://localhost:5080" -ForegroundColor Green
}
