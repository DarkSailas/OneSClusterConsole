#requires -Version 5.1
param([string]$OutputPath = 'C:\Scripts\1C_RepoHttp\repo-live.json')
# Run locally on the repository server. No IIS or repository changes.
$ErrorActionPreference='Stop'
$SiteName='OneSRepo'
$HostName=([Net.Dns]::GetHostEntry('').HostName).ToLowerInvariant()
$CcrFileName='storage.1ccr'
function Get-Instances {
    foreach ($svc in Get-CimInstance Win32_Service -Filter "PathName LIKE '%crserver.exe%'") {
        $cmd=[Environment]::ExpandEnvironmentVariables($svc.PathName)
        if ($cmd -notmatch '^\s*"?([^"]+\\crserver\.exe)"?(?=\s|$)') { continue }
        $bin=Split-Path $Matches[1] -Parent
        $port=1542
        if ($cmd -match '\s-port\s+"?(\d+)"?(?=\s|$)') { $port=[int]$Matches[1] }
        $root=$null
        if ($cmd -match '\s-d\s+(?:"([^"]+)"|(\S+))') { $root=$Matches[1]+$Matches[2] }
        [pscustomobject]@{
            Name=$svc.Name; Port=$port; Pool="${SiteName}_$port"; Root=$root
            State=$svc.State; Dll=Join-Path $bin 'wsisapi.dll'
        }
    }
}

    Import-Module WebAdministration
    $siteRoot=[Environment]::ExpandEnvironmentVariables((Get-Item "IIS:\Sites\$SiteName").physicalPath).TrimEnd('\')
    $shortRoot=Join-Path $siteRoot '_short'
$bound=@{}
foreach ($item in Get-WebApplication -Site $SiteName) {
    $physical=[Environment]::ExpandEnvironmentVariables($item.PhysicalPath).TrimEnd('\')
    if ($physical -ne "$shortRoot$($item.Path.Replace('/','\'))") { continue }
    $file=Join-Path $physical $CcrFileName
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { continue }
    $connection=([xml][IO.File]::ReadAllText($file)).repository.connectString
    if ($connection) { $bound[$connection]="https://$HostName$($item.Path)" }
}
$instances=@(Get-Instances | Where-Object State -eq Running)
if (!$instances.Count) { throw 'No running crserver services' }
$items=@(foreach ($s in $instances) {
    if (!$s.Root -or $s.Root -notmatch '^(?:[A-Z]:\\|\\\\)') { throw 'Invalid crserver -d' }
    $platform=(Get-Item -LiteralPath $s.Dll).VersionInfo.FileVersion
    foreach ($folder in Get-ChildItem -LiteralPath $s.Root -Directory) {
        if ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
        $file=Join-Path $folder.FullName '1cv8ddb.1CD'
        if (!(Test-Path -LiteralPath $file -PathType Leaf)) { continue }
        [pscustomobject]@{
            Host=$HostName; Port=$s.Port; Repository=$folder.Name; Directory=$folder.FullName
            Platform=[string]$platform; OldAddress="tcp://$($HostName):$($s.Port)/$($folder.Name)"
            ShortAddress=[string]$bound["tcp://localhost:$($s.Port)/$($folder.Name)"]
            LastModified=(Get-Item -LiteralPath $file).LastWriteTimeUtc.ToString('O')
        }
    }
})
$tmp="$OutputPath.$([guid]::NewGuid()).tmp"
@{Host=$HostName; CheckedAt=[DateTime]::UtcNow.ToString('O'); Items=$items} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $tmp -Encoding UTF8
if ([IO.File]::Exists($OutputPath)) { [IO.File]::Replace($tmp,$OutputPath,($OutputPath+'.bak')) }
else { [IO.File]::Move($tmp,$OutputPath) }
