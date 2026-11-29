$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or !(Test-Path "$PSScriptRoot/collectible-lab.json")){throw 'Dedicated guest only'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'External adapter active'}
if(Get-Process Wulin -ErrorAction SilentlyContinue){throw 'Both guest games must be stopped'}
$manifest=Get-Content "$PSScriptRoot/collectible-candidate.json" -Raw|ConvertFrom-Json
$dll='HerosAdventureCoop.Diagnostics.dll';$observer='HerosAdventureCoop.QA.CollectibleObserver.dll'
$old='2BF42E633DEF617D29C1314C90092637CACA81F02AC5A9088458524A0A40EB64'
$src="$PSScriptRoot/candidate/$dll"
if((Get-FileHash $src).Hash -cne $manifest.Candidate -or [Reflection.AssemblyName]::GetAssemblyName($src).Version -ne [version]'0.9.1.0' -or
    (Get-FileHash "$PSScriptRoot/candidate/$observer").Hash -cne $manifest.Observer){throw 'Candidate input mismatch'}
$rows=foreach($role in 'Host','Join'){
    $d="C:\HeroDual\$role"
    $last=Get-ChildItem "$d/process-*.json" | Sort-Object LastWriteTimeUtc | Select-Object -Last 1
    $p=Get-Content -LiteralPath $last.FullName -Raw|ConvertFrom-Json
    if($p.Profile -cne "C:\Users\Hero$role" -or $p.Account -cne "Hero$role" -or (Get-Content "$d/exit-$($p.Attempt).txt" -Raw) -notmatch '^exit=0 '){throw 'Identity or prior exit mismatch'}
    $dest="$d/BepInEx/plugins"
    $prior=(Get-FileHash "$dest/$dll").Hash
    if($prior -cne $old -and $prior -cne $manifest.Previous -and $prior -cne $manifest.Candidate){throw 'Unrecognized previous release'}
    [pscustomobject]@{Role=$role;PID=$p.PID;Previous=$prior;Next=$manifest.Candidate;Observer=$manifest.Observer;Plugins=$dest}
}
foreach($row in $rows){
    $dir=$row.Plugins;$p="$dir/$dll"
    if($row.Previous -cne $row.Next){
        $pending="$p.pending";Copy-Item -LiteralPath $src -Destination $pending
        if((Get-FileHash $pending).Hash -cne $row.Next){throw 'Invalid staging copy'}
        [IO.File]::Replace($pending,$p,"C:\HeroDual\$($row.Role)\backup-$($row.Previous)-$([guid]::NewGuid().ToString('N')).dll")
    }
    if(!(Test-Path "$dir/$observer")){Copy-Item "$PSScriptRoot/candidate/$observer" "$dir/$observer"}
    if($row.Role -ceq 'Host' -and $manifest.RaceSHA256){
        $race='HerosAdventureCoop.QA.ShrineRace.dll'
        if((Get-FileHash "$PSScriptRoot/candidate/$race").Hash -cne $manifest.RaceSHA256){throw 'QA race helper mismatch'}
        if(!(Test-Path "$dir/$race")){Copy-Item "$PSScriptRoot/candidate/$race" "$dir/$race"}
        if((Get-FileHash "$dir/$race").Hash -cne $manifest.RaceSHA256){throw 'Installed race helper mismatch'}
    }
    if((Get-FileHash $p).Hash -cne $row.Next -or (Get-FileHash "$dir/$observer").Hash -cne $row.Observer){throw 'Installed candidate or observer mismatch'}
}
$rows|ConvertTo-Json|Set-Content "C:\HeroResults\candidate-$($manifest.Candidate).json"
