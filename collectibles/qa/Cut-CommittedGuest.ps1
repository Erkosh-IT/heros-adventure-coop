param(
    [Parameter(Mandatory)][int]$WinnerPID,
    [Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Winner,
    [Parameter(Mandatory)][ValidateSet('1301/11','1400/6')][string]$Key,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before
)
$ErrorActionPreference='Stop'
$pin='6BF4432035263E46CD59B362B23318CC0796A45DCD4E85E5FD18831B586DE350'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or !(Test-Path "$PSScriptRoot/collectible-lab.json")){throw 'Disposable collectible guest required'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'External adapter active'}
$map,$building=$Key.Split('/')
$winnerActor=if($Winner -ceq 'Host'){0}else{1}
$item,$qty=if($map -eq '1301'){23204,2}else{27103,1}
$sha=[Security.Cryptography.SHA256]::Create()
try{
    $roles=foreach($role in 'Host','Join'){
        $d="C:\HeroDual\$role"
        $p=@(Get-Process Wulin | Where-Object Path -ceq "$d\Wulin.exe")
        if($p.Count -ne 1 -or ($role -ceq $Winner -and $p[0].Id -ne $WinnerPID) -or
            (Get-FileHash "$d/BepInEx/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $pin){throw "$role wrong game process or candidate"}
        $id=$p[0].Id
        $old=Get-Content "C:\HeroResults/$Before-$role-process-*.json" -Raw|ConvertFrom-Json
        if($old.PID -ne $id -or $old.Account -cne "Hero$role" -or $old.Profile -cne "C:\Users\Hero$role"){throw 'Pre-trial identity mismatch'}
        $cfg=Get-Content "$d/BepInEx/config/local.herosadventure.coop.diagnostics.cfg" -Raw
        if($cfg -notmatch '(?m)^SessionToken = ([0-9A-Fa-f]{32})\s*$'){throw 'Unknown pairing'}
        $campaign=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::ASCII.GetBytes($Matches[1].ToLowerInvariant()))).Replace('-','').ToLowerInvariant()
        $leaf=if($map -eq '1301'){"$($role.ToLowerInvariant()).json"}else{"map-$map-building-$building-$($role.ToLowerInvariant()).json"}
        $receiptFile="$d/BepInEx/coop-pickup/$campaign/$leaf"
        $record=Get-Content $receiptFile -Raw|ConvertFrom-Json
        $actor=if($role -ceq 'Host'){0}else{1}
        $native=if($role -ceq $Winner){2}else{4}
        $allowedPhase=if($role -ceq 'Join' -and $Winner -ceq 'Join'){@(1,2)}else{@(2)}
        if($record.Campaign -cne $campaign -or $record.Actor -ne $actor -or $record.Phase -notin $allowedPhase -or $record.Native -ne $native -or
            $record.Winner -ne $winnerActor -or $record.Receipt -le 0 -or $record.Before -lt 0){throw "$role durable receipt not fully applied"}
        if($role -ceq 'Join' -and !(Select-String -LiteralPath "$d/BepInEx/LogOutput.log" -SimpleMatch "state phase=Collected winner=$winnerActor receipt=$($record.Receipt) key=$Key" -Quiet)){throw 'Join has not actually received the authoritative commitment'}
        $count=[long]$record.Before+$(if($role -ceq $Winner){$qty}else{0})
        $obs=Get-Content "$d/BepInEx/LogOutput.log"|Where-Object {$_ -cmatch "COLLECTIBLE QA state utc=\S+ pid=$id frame=\d+ map=$map "}|Select-Object -Last 1
        if($obs -notmatch " item=$item count=$count story=False control=True building=$building name=\S+ exact=True picked=True "){throw "$role native readback disagrees"}
        $manifest=Get-Content "C:\HeroResults/qa-$Before-$role/slot.json" -Raw|ConvertFrom-Json
        $members=foreach($file in 'SaveObjectMapManager.save','SaveObjectPlayerTeam.save'){
            $entry=@($manifest|Where-Object File -ceq $file)
            $path="$($old.Profile)\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0\$file"
            $sum=(Get-FileHash -LiteralPath $path).Hash
            if($entry.Count -ne 1 -or $entry[0].SHA256 -cne $sum){throw "$role named native slot already changed"}
            [pscustomobject]@{File=$file;SHA256=$sum}
        }
        [pscustomobject]@{Role=$role;PID=$id;Before=$record.Before;Count=$count;Picked=$true;Phase=$record.Phase;Native=$native;Receipt=$record.Receipt.ToString();Campaign=$campaign;Slot=$members}
    }
}finally{$sha.Dispose()}
if($roles[0].Receipt -cne $roles[1].Receipt -or $roles[0].Campaign -cne $roles[1].Campaign){throw 'Disagreeing receipts'}
$live=Get-Process -Id $WinnerPID
if($live.Path -cne "C:\HeroDual\$Winner\Wulin.exe"){throw 'Winner process changed'}
$out="C:\HeroResults/committed-cut-$Winner-$WinnerPID.json"
$report=@{Key=$Key;Winner=$Winner;WinnerPID=$WinnerPID;Utc=[datetime]::UtcNow.ToString('o');Candidate=$pin;BeforeTag=$Before;Clients=$roles}
$bytes=[Text.Encoding]::UTF8.GetBytes(($report|ConvertTo-Json -Depth 6))
$stream=[IO.FileStream]::new($out,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read,4096,[IO.FileOptions]::WriteThrough)
try{$stream.Write($bytes,0,$bytes.Length);$stream.Flush($true)}finally{$stream.Dispose()}
$live.Kill()
if(!$live.WaitForExit(10000)){throw 'Disposable winner still running'}
