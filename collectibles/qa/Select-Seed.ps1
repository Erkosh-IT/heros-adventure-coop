param([ValidateSet('shrine','forest')][string]$Seed,[ValidatePattern('^\d{3}$')][string]$Tag,[ValidateSet('new','same')][string]$Campaign)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or !(Test-Path "$PSScriptRoot/collectible-lab.json") -or (Get-Process Wulin -ErrorAction SilentlyContinue)){throw 'Stopped isolated guest required'}
$name=if($Seed -eq 'forest'){'forest'}else{'test-slots'}
$from="$PSScriptRoot/$name";$manifest=Get-Content "$from/manifest.json" -Raw|ConvertFrom-Json
if($manifest.Members.Count -ne 32 -or $manifest.SteamDLL -cne '42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431'){throw 'Invalid native seed'}
. "$PSScriptRoot/SlotFiles.ps1"
$token=[guid]::NewGuid().ToString('N')
$rows=foreach($role in 'Host','Join'){
    $game="C:\HeroDual\$role";$profile="C:\Users\Hero$role"
    $p=Get-ChildItem "$game/process-*.json" -File|Sort-Object LastWriteTimeUtc|Select-Object -Last 1
    $proc=Get-Content $p.FullName -Raw|ConvertFrom-Json
    if($proc.Profile -cne $profile -or $proc.Account -cne "Hero$role" -or (Get-Content "$game/exit-$($proc.Attempt).txt" -Raw) -notmatch '^exit=0 '){throw 'Missing normal exit before switching local slot'}
    $dir="$profile\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930";$dest="$dir\Save0";$temp="$dir\QA-pending-$Tag";$back="$game\stopped-slot-$Tag"
    if(!(Test-Path $dest) -or (Test-Path $temp) -or (Test-Path $back) -or (Resolve-Path $dest).Path -cne $dest -or ((Get-Item $dest).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Unknown disposable slot path'}
    Copy-Item -LiteralPath "$from/$role/Save0" -Destination $temp -Recurse
    $members=@(GetSlotMembers $temp)
    foreach($f in $members){$pair=@($manifest.Members|Where-Object {$_.Role -ceq $role -and $_.File -ceq $f.Name});if($pair.Count -ne 1 -or (Get-FileHash $f.FullName).Hash -cne $pair[0].SHA256){throw 'Slot fingerprint mismatch'}}
    if($members.Count -ne 16){throw 'Unexpected number of native save members'}
    [IO.Directory]::Move($dest,$back)
    try{[IO.Directory]::Move($temp,$dest)}catch{[IO.Directory]::Move($back,$dest);throw}
    if($Campaign -eq 'new'){
        $cfg="$game/BepInEx/config/local.herosadventure.coop.diagnostics.cfg";$t=[IO.File]::ReadAllText($cfg)
        $pattern='(?m)^SessionToken = [a-fA-F0-9]{32}\s*$'
        if([regex]::Matches($t,$pattern).Count -ne 1){throw 'Unknown campaign configuration'}
        [IO.File]::WriteAllText($cfg,[regex]::Replace($t,$pattern,"SessionToken = $token"+[Environment]::NewLine))
    }
    [pscustomobject]@{Role=$role;Seed=$Seed;Campaign=$Campaign;PID=$proc.PID;Profile=$profile;Members=$members.Count;MapSave=(Get-FileHash "$dest/SaveObjectMapManager.save").Hash}
}
$rows|ConvertTo-Json|Set-Content "C:\HeroResults\seed-$Tag.json"
