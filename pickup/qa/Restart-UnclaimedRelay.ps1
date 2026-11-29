$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Guest controller only'}
$results='C:\HeroResults';$root='C:\HeroDual'
$r=Get-Content C:\HeroSmoke\character-release.json -Raw|ConvertFrom-Json
$u=Get-Content C:\HeroSmoke\pickup-relay-handoff.json -Raw|ConvertFrom-Json
if($r.Case -cne 'JoinFirst' -or $r.SHA256 -cne $u.Plugin -or $r.RelaySHA256 -cne $u.Previous -or
    (Get-FileHash "$PSScriptRoot\Relay-PickupLoss.ps1").Hash -cne $u.Previous -or
    (Get-FileHash "$PSScriptRoot\Relay-PickupLoss-Next.ps1").Hash -cne $u.Next -or
    (Get-FileHash $PSCommandPath).Hash -cne $u.Handoff){throw 'Unexpected relay or staging identity'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'External networking enabled'}
foreach($p in "$root\stop-pickup-relay","$root\pickup-relay-ready2","$results\pickup-loss-after-handoff.jsonl","$results\pickup-relay-handoff.json"){if(Test-Path $p){throw 'Handoff already started'}}
function CheckFree {
    foreach($role in 'Host','Join'){
        $game="$root\$role"
        if((Get-FileHash "$game\BepInEx\plugins\HerosAdventureCoop.Diagnostics.dll").Hash -cne $u.Plugin){throw 'Unexpected production build'}
        $stream=[IO.File]::Open("$game\BepInEx\LogOutput.log",[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::ReadWrite)
        try{$reader=[IO.StreamReader]::new($stream);try{$log=$reader.ReadToEnd()}finally{$reader.Dispose()}}finally{$stream.Dispose()}
        if($log -match 'PICKUP (CLICK|RESERVED|GRANTED|COMMITTED|EMPTY|DISABLED)|SHRINE QA (before-mark|after-mark)' -or
            $log -notmatch 'PICKUP READY actor=[01] map=1301 building=11 item=23204 quantity=2 phase=Free' -or
            $log -notmatch 'SHRINE QA state [^\r\n]+item=23204 count=0 [^\r\n]+exact=True picked=False'){throw "$role lacks untouched in-game checkpoint"}
    }
    $rows=@(Get-Content "$results\pickup-loss.jsonl" | ForEach-Object {$_|ConvertFrom-Json})
    if(!$rows.Count -or $rows[0].SHA256 -cne $u.Previous -or @($rows|Where-Object {$_.Event -cnotin 'ready','host-bound','join-bound','stopped'}).Count){throw 'Prior loss experiment already used or failed'}
}
CheckFree
$ports=@(Get-NetUDPEndpoint -LocalAddress '127.0.0.1' -LocalPort 32182)
if($ports.Count -ne 1){throw 'One original relay socket required'}
$prior=Get-Process -Id $ports[0].OwningProcess
$wmi=Get-CimInstance Win32_Process -Filter "ProcessId=$($prior.Id)"
if($prior.Path -ine "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -or
    ([string]$wmi.CommandLine).TrimEnd() -notmatch '(?i)-NoProfile\s+-ExecutionPolicy\s+Bypass\s+-File\s+C:\\HeroSmoke\\Relay-PickupLoss\.ps1"?$'){throw 'Unexpected listener identity'}
[IO.File]::WriteAllText("$root\stop-pickup-relay",'stop before any claim')
if(!$prior.WaitForExit(15000)){throw 'Prior relay still active'}
CheckFree
$last=Get-Content "$results\pickup-loss.jsonl" -Tail 1|ConvertFrom-Json
if($last.Event -cne 'stopped' -or $last.AllFourRetried -or @($last.Matching.PSObject.Properties|Where-Object Value -ne 0).Count){throw 'Missing original zero-loss-receipt cutoff'}
Remove-Item -LiteralPath 'C:\HeroDual\stop-pickup-relay'
$proc=Start-Process "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File C:\HeroSmoke\Relay-PickupLoss-Next.ps1' -WindowStyle Hidden -PassThru
$limit=[datetime]::UtcNow.AddSeconds(25)
while(!(Test-Path "$root\pickup-relay-ready2")){
    if($proc.HasExited -or [datetime]::UtcNow -ge $limit){throw 'Revised relay did not start'}
    Start-Sleep -Milliseconds 100
}
$new=Get-NetUDPEndpoint -LocalAddress '127.0.0.1' -LocalPort 32182
if($new.OwningProcess -ne $proc.Id){throw 'Unexpected new socket owner'}
@{Previous=$u.Previous;Next=$u.Next;Handoff=$u.Handoff;Plugin=$u.Plugin;BeforeLogSHA256=(Get-FileHash "$results\pickup-loss.jsonl").Hash;
    PreviousPID=$prior.Id;NextPID=$proc.Id;AllStagesUntouched=$true;Utc=[datetime]::UtcNow.ToString('o')}|
    ConvertTo-Json|Set-Content "$results\pickup-relay-handoff.json" -Encoding UTF8
