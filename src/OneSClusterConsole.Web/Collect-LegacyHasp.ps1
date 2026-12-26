param(
    [Parameter(Mandatory = $true)][string]$DllPath,
    [Parameter(Mandatory = $true)][string]$Hosts
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$dll = (Resolve-Path -LiteralPath $DllPath).Path.Replace('"', '""')
Add-Type -TypeDefinition @"
using System.Runtime.InteropServices;
public static class LegacyHaspNative
{
    [DllImport(@"$dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    public static extern void mightyfunc(string request, [Out] byte[] response, ref int length);
}
"@

function Invoke-Monitor([string]$Command) {
    $buffer = New-Object byte[] 1048577
    $length = $buffer.Length - 1
    [LegacyHaspNative]::mightyfunc($Command, $buffer, [ref]$length)
    $end = [Array]::IndexOf($buffer, [byte]0)
    if ($end -lt 0 -or $length -gt $buffer.Length) { throw 'Legacy HASP response exceeded the buffer.' }
    [Text.Encoding]::Default.GetString($buffer, 0, $end).Trim()
}

function Read-Fields([string]$Line) {
    $result = @{}
    foreach ($field in [regex]::Matches($Line, '([A-Z_]+)=(?:"([^"]*)"|([^,]*))')) {
        $result[$field.Groups[1].Value] = if ($field.Groups[2].Success) { $field.Groups[2].Value } else { $field.Groups[3].Value }
    }
    $result
}

$byAddress = @{}
foreach ($hostname in $Hosts.Split(',')) {
    try {
        foreach ($ipAddress in [Net.Dns]::GetHostAddresses($hostname)) {
            if ($ipAddress.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetwork) {
                $byAddress[$ipAddress.ToString()] = $hostname
            }
        }
    } catch { }
}
if (!$byAddress.Count) { throw 'No legacy HASP hosts resolved to an IPv4 address.' }

@"
[NH_COMMON]
NH_TCPIP=Enabled
NH_IPX=Disabled
NH_NETBIOS=Disabled
[NH_TCPIP]
NH_SERVER_ADDR=$($byAddress.Keys -join ',')
NH_USE_BROADCAST=Disabled
NH_TCPIP_METHOD=UDP
"@ | Set-Content -LiteralPath '.\nethasp.ini' -Encoding ASCII

if ((Invoke-Monitor 'SET CONFIG,FILENAME=".\nethasp.ini"') -ne 'OK') { throw 'Legacy HASP configuration rejected.' }
$scan = Invoke-Monitor 'SCAN SERVERS'
$deadline = [DateTime]::UtcNow.AddSeconds(45)
while ($scan -eq 'SCANNING' -and [DateTime]::UtcNow -lt $deadline) {
    Start-Sleep -Milliseconds 500
    $scan = Invoke-Monitor 'STATUS'
}
if ($scan -ne 'OK') { throw 'Legacy HASP discovery did not finish.' }

$modules = New-Object 'System.Collections.Generic.List[object]'
foreach ($line in (Invoke-Monitor 'GET SERVERS') -split '[\r\n]+') {
    $manager = Read-Fields $line
    if ($manager.ID -notmatch '^\d+$' -or $manager.PROT -notmatch '^(?:UDP|TCP)\(([\d.]+)\)') { continue }
    $hostname = $byAddress[$Matches[1]]
    if (!$hostname) { continue }
    foreach ($moduleLine in (Invoke-Monitor ('GET MODULES,ID=' + $manager.ID)) -split '[\r\n]+') {
        $module = Read-Fields $moduleLine
        if ($module.MA -notmatch '^[0-9A-Fa-f]+$' -or $module.CURR -notmatch '^\d+$' -or $module.MAX -notmatch '^-?\d+$') { continue }
        $record = [pscustomobject]@{ Host = $hostname; Manager = $manager.ID; Module = $module.MA;
            Used = [int]$module.CURR; Total = [int]$module.MAX; Connections = @(); ConnectionsReady = ([int]$module.CURR -eq 0) }
        $modules.Add($record)
        [Console]::WriteLine(($record | ConvertTo-Json -Compress -Depth 4))
    }
}
foreach ($record in $modules) {
    if ($record.Total -gt 0) { continue }
    $slots = @(foreach ($line in (Invoke-Monitor ('GET SLOTS,ID=' + $record.Manager + ',MA="' + $record.Module + '"')) -split '[\r\n]+') {
        $slot = Read-Fields $line
        if ($slot.SLOT -match '^\d+$') { $slot }
    })
    if (!$slots.Count -or @($slots | Where-Object { $_.MAX -notmatch '^[1-9]\d*$' -or $_.CURR -notmatch '^\d+$' }).Count) { continue }
    $occupied = ($slots | ForEach-Object { [int]$_.CURR } | Measure-Object -Sum).Sum
    if ($occupied -ne $record.Used) { continue }
    $record.Total = [int]($slots | ForEach-Object { [int]$_.MAX } | Measure-Object -Sum).Sum
    [Console]::WriteLine(($record | ConvertTo-Json -Compress -Depth 4))
}
