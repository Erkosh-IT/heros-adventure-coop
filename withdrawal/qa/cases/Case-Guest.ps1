param([Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Tag)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke'){throw 'Offline guest controller required'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {
    $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
}).Count){throw 'Non-loopback route in test guest'}
$lab=Get-Content "$PSScriptRoot/recovery-lab.json" -Raw|ConvertFrom-Json
$pin=(Get-Content "$PSScriptRoot/withdrawal-case-candidate.txt" -Raw).Trim()
$fund='C:\HeroDual\withdrawal-funded'
$f=Get-Content "$fund/funded.json" -Raw|ConvertFrom-Json
$id=([guid](Get-Content "$PSScriptRoot/campaign.txt" -Raw)).ToString('N')
$src=$f.SourceTag
if($lab.Scope -cne 'TheLastGame GSE 0.9.6 disposable withdrawal' -or $pin -cne $lab.Candidate -or
    $f.Campaign -cne $id -or $src -cnotmatch '^\d{3}$' -or (Get-FileHash "$fund/ledger.bin").Hash -cne $f.Ledger -or
    (Get-FileHash "C:\HeroResults/qa-$src-Host/deposit-ledger.bin").Hash -cne $f.Ledger){throw 'Unexpected funded checkpoint'}
if($pin -cne $f.Candidate096){
    $verified=$f.Candidate096
    foreach($record in 'withdrawal-repin.json','withdrawal-repin-final.json'){
        $repin=Get-Content "C:\HeroResults/$record" -Raw|ConvertFrom-Json
        if($repin.From -cne $verified -or $repin.To -ceq $verified -or $repin.To -cnotmatch '^[A-F0-9]{64}$' -or $repin.Campaign -cne $id -or
            $repin.Ledger -cne $f.Ledger -or $repin.VerifiedRoleBinaries -ne 2 -or $repin.VerifiedNativeMembers -ne 32){throw 'Unexpected candidate repin'}
        $verified=$repin.To
        if($verified -ceq $pin){break}
    }
    if($verified -cne $pin){throw 'Active candidate not proven by repin chain'}
}
$spec=Get-Content "$PSScriptRoot/case96-$Tag.json" -Raw|ConvertFrom-Json
$case=$spec.Case
if($case -cnotin 'A','B','C','D','E','H','Mid','Forest','Mixed','Title'){throw 'Unknown withdrawal experiment'}
if($case -ceq 'Title'){if($spec.Action -cne 'install'){throw 'Unknown title helper action'};& "$PSScriptRoot/Install-TitleGuest.ps1" -Tag $Tag;return}
if($case -ceq 'Mixed'){& "$PSScriptRoot/Mixed-Guest.ps1" -Tag $Tag -Action $spec.Action;return}
. "$PSScriptRoot/SlotFiles.ps1"
function Be($role){"C:\HeroDual\$role\BepInEx"}
function Slot($role){"C:\Users\Hero$role\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"}
function Snap($slot){
    @(Get-ChildItem -LiteralPath $slot -Force -File|Sort-Object Name|ForEach-Object{
        if(($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $_.Length -gt 1MB){throw 'Unexpected save member'}
        [pscustomobject]@{File=$_.Name;Bytes=$_.Length;SHA256=(Get-FileHash -LiteralPath $_.FullName).Hash}
    })
}
function RegularDir($d){$item=Get-Item -LiteralPath $d;if(!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Unexpected folder $d"}}
function ReadLog($file){
    $stream=[IO.File]::Open($file,'Open','Read',([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    $reader=New-Object IO.StreamReader $stream
    try{$reader.ReadToEnd()}finally{$reader.Dispose();$stream.Dispose()}
}
$ledger="$(Be Host)\coop-stash-deposit-v1\$id\ledger.bin"
$recipient="$(Be Join)\coop-withdrawal-v1\$id\recipient.bin"
foreach($s in 'Host','Join'){
    $be=Be $s
    if((Get-FileHash "$be/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $pin){throw "Wrong candidate on $s"}
}
$out="C:\HeroResults\withdrawal-case-$Tag-$case"
if(Test-Path $out){throw 'Case tag already used'}
[void][IO.Directory]::CreateDirectory($out)
if($spec.Action -ceq 'restore'){
    if(Get-Process Wulin -ErrorAction SilentlyContinue){throw 'Both processes must be stopped to restore a disposable checkpoint'}
    $backup="C:\HeroDual\withdrawal-case-archive-$Tag"
    if(Test-Path $backup){throw 'Case archive occupied'}
    [void][IO.Directory]::CreateDirectory($backup)
    foreach($s in 'Host','Join'){
        $slot=Slot $s
        RegularDir $slot
        RegularDir "$fund/$s"
        $original=@(GetSlotMembers "$fund/$s")
        $expected=Get-Content "C:\HeroResults/qa-$src-$s/slot.json" -Raw|ConvertFrom-Json
        if($expected.Count -ne 16 -or $original.Count -ne 16 -or
            (Compare-Object $expected @(Snap "$fund/$s") -Property File,Bytes,SHA256)){throw "Funded checkpoint mismatch $s"}
        [void][IO.Directory]::CreateDirectory("$backup/$s")
        foreach($file in Get-ChildItem $slot -Force){
            if($file.Name -cnotin $original.Name -or $file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Unexpected resident slot'}
            Copy-Item -LiteralPath $file.FullName -Destination "$backup/$s/$($file.Name)"
            if((Get-FileHash $file.FullName).Hash -cne (Get-FileHash "$backup/$s/$($file.Name)").Hash){throw 'Archive failed'}
        }
        foreach($file in $original){Copy-Item -LiteralPath $file.FullName -Destination "$slot/$($file.Name)" -Force}
        if((Compare-Object $expected @(Snap $slot) -Property File,Bytes,SHA256)){throw 'Restored slot differs'}
        $qa='HerosAdventureCoop.QA.WithdrawalCases.dll'
        $qaPin=(Get-Content "$PSScriptRoot/withdrawal-cases.sha256" -Raw).Trim()
        if($qaPin -cne (Get-FileHash "$PSScriptRoot/$qa").Hash){throw 'Incorrect observer input'}
        $qaDest="$(Be $s)/plugins/$qa"
        if((Test-Path $qaDest) -and (Get-FileHash $qaDest).Hash -ceq 'CCAC119EB20C7091E4E22D0FF9EF68666C31DCAED2F7B494C814837AF62921C1' -and $qaPin -cne 'CCAC119EB20C7091E4E22D0FF9EF68666C31DCAED2F7B494C814837AF62921C1'){
            Move-Item -LiteralPath $qaDest -Destination "$backup/$s-$qa"
        }
        if(!(Test-Path $qaDest)){Copy-Item -LiteralPath "$PSScriptRoot/$qa" -Destination $qaDest}
        if((Get-FileHash $qaDest).Hash -cne $qaPin){throw 'Unexpected observer installation'}
        $navHistory=[IO.Directory]::CreateDirectory("$backup/$s-navigation-inputs").FullName
        foreach($old in Get-ChildItem (Be $s) -File){
            $inputFile=$old.Name -cmatch '^qa-(?:load|personal|personal-map)-\d+\.request(?:\.consumed)?$' -or
                $old.Name -cin 'collectible-qa.action','collectible-qa.cut'
            if($inputFile -and !($old.Attributes -band [IO.FileAttributes]::ReparsePoint)){
                Move-Item -LiteralPath $old.FullName -Destination "$navHistory/$($old.Name)"
            }
        }
    }
    if(Test-Path $recipient){Move-Item -LiteralPath $recipient -Destination "$backup/recipient.bin"}
    Copy-Item -LiteralPath $ledger -Destination "$backup/ledger.bin"
    Copy-Item -LiteralPath "$fund/ledger.bin" -Destination $ledger -Force
    if((Get-FileHash $ledger).Hash -cne $f.Ledger){throw 'Host funded ledger restore failed'}
    if($case -ceq 'H'){
        $cfg="$(Be Join)/config/local.herosadventure.coop.diagnostics.cfg"
        $txt=[IO.File]::ReadAllText($cfg)
        $old='(?m)^Port = 32181\r?$'
        if([regex]::Matches($txt,$old).Count -ne 1 -or (Test-Path "$cfg.pre-traffic")){throw 'Unexpected Join movement port'}
        Copy-Item -LiteralPath $cfg -Destination "$cfg.pre-traffic"
        [IO.File]::WriteAllText($cfg,[regex]::Replace($txt,$old,'Port = 32191'))
        $t=Start-Process "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -WindowStyle Hidden -PassThru -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File C:\HeroSmoke\Withdrawal-TrafficGuest.ps1'
        $until=[datetime]::UtcNow.AddSeconds(30)
        while(!(Test-Path 'C:\HeroDual\withdrawal-traffic.ready')){if($t.HasExited -or [datetime]::UtcNow -gt $until){throw 'Withdrawal relay unavailable'};Start-Sleep -Milliseconds 100}
    }
    @{Action='Restored';Tag=$Tag;Case=$case;FundedTag=$src;Ledger=$f.Ledger;Candidate=$pin;Campaign=$id}|ConvertTo-Json|Set-Content "$out/restored.json"
    return
}
if($spec.Action -ceq 'forest'){
    if($case -cne 'Forest' -or (Get-Process Wulin -ErrorAction SilentlyContinue)){throw 'Stopped disposable forest test required'}
    $fresh=[guid]::NewGuid().ToString('D')
    $joinCfg="$(Be Join)/config/local.herosadventure.coop.diagnostics.cfg"
    if(Test-Path "$joinCfg.pre-traffic"){
        Copy-Item -LiteralPath "$joinCfg.pre-traffic" -Destination $joinCfg -Force
        [IO.File]::WriteAllText('C:\HeroDual\withdrawal-traffic.stop',$Tag)
    }
    foreach($s in 'Host','Join'){
        $cfg="$(Be $s)/config/local.herosadventure.coop.diagnostics.cfg"
        $txt=[IO.File]::ReadAllText($cfg)
        $old=([guid]::ParseExact($id,'N')).ToString('D')
        $regex='(?m)^CampaignId = '+[regex]::Escape($old)+'\r?$'
        if([regex]::Matches($txt,$regex).Count -ne 1){throw 'Missing active case campaign'}
        Copy-Item -LiteralPath $cfg -Destination "$cfg.before-forest-$Tag"
        [IO.File]::WriteAllText($cfg,[regex]::Replace($txt,$regex,"CampaignId = $fresh"))
    }
    [IO.File]::WriteAllText('C:\HeroDual\deposit-test-campaign.txt',$fresh)
    @{Candidate=$pin;Campaign=$fresh;Tag=$Tag}|ConvertTo-Json|Set-Content "$out/forest.json"
    return
}
if($spec.Action -ceq 'traffic'){
    if($case -cne 'H' -or !(Test-Path 'C:\HeroDual\withdrawal-traffic.ready')){throw 'Expected live traffic case'}
    [IO.File]::WriteAllText('C:\HeroDual\withdrawal-traffic.replay',$Tag)
    $until=[datetime]::UtcNow.AddSeconds(25)
    while(!(Test-Path "$out/replay.json")){if([datetime]::UtcNow -gt $until){throw 'No withdrawal traffic replay'};Start-Sleep -Milliseconds 200}
    return
}
if($spec.Action -cnotin 'arm','wait','cut'){throw 'Unknown case action'}
$points=@{A='before-reserve';B='reserved-before-permit';C='added-before-save';D='saved-before-proof';E='finalized-before-ack';Mid='mid-save'}
$role=if($case -cin 'A','B','E'){'Host'}else{'Join'}
$be=Be $role
if($spec.Action -ne 'wait'){
    $game=@(Get-Process Wulin -ErrorAction Stop|Where-Object Path -ieq "C:\HeroDual\$role\Wulin.exe")
    if($game.Count -ne 1 -or !(ReadLog "$be/LogOutput.log").Contains("WITHDRAW QA CUT READY role=$role pid=$($game[0].Id) pin=$pin")){throw 'Pinned observer not ready'}
    $gamePid=$game[0].Id
    $birth=$game[0].StartTime.ToUniversalTime().Ticks
    $prefix="$be/qa-cut96-$gamePid-$birth"
    foreach($suffix in '.arm','.claimed','.witness'){if(Test-Path "$prefix$suffix"){throw "Observer already armed $gamePid"}}
    $counterpart=if($role -ceq 'Host'){'Join'}else{'Host'}
    $other=@(Get-Process Wulin -ErrorAction Stop|Where-Object Path -ieq "C:\HeroDual\$counterpart\Wulin.exe")
    if($other.Count -ne 1){throw 'Second real game required'}
    $initial=@{Case=$case;Point=$points[$case];Candidate=$pin;Campaign=$id;Role=$role;PID=$gamePid;StartedTicks=$birth;Peer=$other[0].Id;
        HostSlot=@(Snap (Slot Host));JoinSlot=@(Snap (Slot Join));InitialLedger=(Get-FileHash $ledger).Hash}
    $initial|ConvertTo-Json -Depth 5|Set-Content "$out/initial.json"
    @{PID=$gamePid;StartedTicks=$birth;Role=$role;Candidate=$pin;Campaign=$id;Point=$points[$case];ExpiresUTC=[datetime]::UtcNow.AddMinutes(9).ToString('o')}|
        ConvertTo-Json|Set-Content "$prefix.new" -Encoding ascii
    [IO.File]::Move("$prefix.new","$prefix.arm")
    if($spec.Action -ceq 'arm'){return}
    & "$PSScriptRoot/Invoke-TransferGuest.ps1" -Mode request -Role Join
}else{
    if($spec.ArmTag -cnotmatch '^\d{3}$' -or [int]$spec.ArmTag -ge [int]$Tag){throw 'Unexpected arm stage'}
    $initial=Get-Content "C:\HeroResults/withdrawal-case-$($spec.ArmTag)-$case/initial.json" -Raw|ConvertFrom-Json
    $gamePid=$initial.PID
    $birth=$initial.StartedTicks
    $prefix="$be/qa-cut96-$gamePid-$birth"
}
$until=[datetime]::UtcNow.AddSeconds(100)
while(!(Test-Path "$prefix.witness") -or (Get-Process -Id $gamePid -ErrorAction SilentlyContinue)){
    if([datetime]::UtcNow -gt $until){
        if(Test-Path "$prefix.witness"){Copy-Item -LiteralPath "$prefix.witness" -Destination "$out/attempted-witness.json"}
        [IO.File]::WriteAllText("$out/attempted-$role.log",(ReadLog "$be/LogOutput.log"))
        @{Case=$case;Expected=$points[$case];PID=$gamePid;GameStillRunning=[bool](Get-Process -Id $gamePid -ErrorAction SilentlyContinue);
          HostSlot=@(Snap (Slot Host));JoinSlot=@(Snap (Slot Join));Ledger=(Get-FileHash $ledger).Hash}|
            ConvertTo-Json -Depth 5|Set-Content "$out/termination-unverified.json"
        throw "No witnessed termination for $case"
    }
    Start-Sleep -Milliseconds 200
}
$w=Get-Content "$prefix.witness" -Raw|ConvertFrom-Json
if($w.PID -ne $gamePid -or $w.StartedTicks -ne $birth -or $w.Role -cne $role -or $w.Campaign -cne $id -or $w.Candidate -cne $pin -or
    $w.Pills -ne 1 -or $w.Requested -cne $points[$case] -or [guid]$w.Receipt -eq [guid]::Empty){throw 'Cut witness differs'}
$roleGame="C:\HeroDual\$role"
$incarnations=@(Get-ChildItem "$roleGame/process-*.json" -File|ForEach-Object {
    Get-Content -LiteralPath $_.FullName -Raw|ConvertFrom-Json
}|Where-Object {$_.PID -eq $gamePid -and $_.Account -ceq "Hero$role"}|Sort-Object StartedUtc -Descending)
if(!$incarnations.Count){throw 'Killed game was not recorded by the launcher'}
$exitPath="$roleGame/exit-$($incarnations[0].Attempt).txt"
$timer=[Diagnostics.Stopwatch]::StartNew()
while(!(Test-Path -LiteralPath $exitPath)){if($timer.Elapsed.TotalSeconds -gt 12){throw 'Missing process exit record'};Start-Sleep -Milliseconds 200}
$exitText=(Get-Content $exitPath -Raw).Trim()
if($exitText -cnotmatch '^exit=(-?\d+) ' -or [int]$Matches[1] -eq 0){throw 'Unexpected controlled termination exit code'}
$code=[int]$Matches[1]
Copy-Item -LiteralPath $exitPath -Destination "$out/process-exit.txt"
Copy-Item -LiteralPath "$prefix.witness" -Destination "$out/witness.json"
foreach($s in 'Join','Host'){
    [IO.File]::WriteAllText("$out/$s.log",(ReadLog "$(Be $s)/LogOutput.log"))
}
$hostAfter=@(Snap (Slot Host));$joinAfter=@(Snap (Slot Join))
$changed=@($joinAfter | Where-Object {$row=$_;$old=@($initial.JoinSlot|Where-Object File -ceq $row.File);$old.Count -ne 1 -or $old[0].SHA256 -cne $row.SHA256}|ForEach-Object File)
$missing=@($initial.JoinSlot|Where-Object File -cnotin $joinAfter.File|ForEach-Object File)
$same=@($initial.JoinSlot|Where-Object {$_.File -cne 'SaveObjectRandomBattle.save' -and $_.File -cnotin $changed -and $_.File -cnotin $missing}|ForEach-Object File)
if($case -ceq 'Mid' -and ((!$changed.Count -and !$missing.Count) -or !$same.Count)){throw 'Interrupted process but mixed Save0 generation unproven'}
if((Compare-Object $initial.HostSlot $hostAfter -Property File,SHA256)){throw 'Unrelated Host save changed'}
if($case -cin 'A','B','C','E' -and ($changed.Count -or $missing.Count)){throw 'Unexpected native slot change'}
$peerPid=if($case -ceq 'E'){(Get-Process Wulin|Where-Object Path -ieq 'C:\HeroDual\Join\Wulin.exe').Id}else{$initial.Peer}
if(!(Get-Process -Id $peerPid -ErrorAction SilentlyContinue)){throw 'Surviving game not running'}
Copy-Item -LiteralPath $ledger -Destination "$out/ledger.bin"
if(Test-Path $recipient){Copy-Item -LiteralPath $recipient -Destination "$out/recipient.bin"}
@{Case=$case;Role=$role;StoppedPID=$gamePid;ExitCode=$code;SurvivorPID=$peerPid;Campaign=$id;Candidate=$pin;Receipt=$w.Receipt;
    JoinChanged=$changed;JoinMissing=$missing;JoinUnchangedActive=$same;HostSlot=$hostAfter;JoinSlot=$joinAfter;Ledger=(Get-FileHash $ledger).Hash}|
    ConvertTo-Json -Depth 5|Set-Content "$out/stopped.json"
