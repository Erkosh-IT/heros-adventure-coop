param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Before,[Parameter(Mandatory)][string]$Cut,
    [Parameter(Mandatory)][string]$Preimage,[Parameter(Mandatory)][string]$Saved,[Parameter(Mandatory)][string]$Reload,[Parameter(Mandatory)][string]$Retry)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$d="$r/results"
$pin=(Get-Content "$r/control/withdrawal-case-candidate.txt" -Raw).Trim()
function ReadJson($p){$value=Get-Content -LiteralPath $p -Raw|ConvertFrom-Json; $value}
function Require($ok,$reason){if(!$ok){throw "Replay evidence: $reason"}}
function CheckFrame($path){
    Add-Type -AssemblyName System.Drawing
    $image=[Drawing.Bitmap]::new($path)
    try{
        Require ($image.Width -ge 640 -and $image.Height -ge 360) 'invalid screenshot dimensions'
        $colors=[Collections.Generic.HashSet[int]]::new()
        foreach($x in 1..12){foreach($y in 1..9){
            [void]$colors.Add($image.GetPixel([int]($image.Width*$x/13),[int]($image.Height*$y/10)).ToArgb())
        }}
        Require ($colors.Count -ge 8) 'screenshot is blank or nearly uniform'
    }finally{$image.Dispose()}
}
function Native($tag,$role,$count,$revision){
    $dir="$d/qa-$tag-$role"
    $build=ReadJson "$dir/build.json"
    $proc=ReadJson "$d/$tag-$role-process-$($build.Attempt).json"
    Require ($build.CandidateSHA256 -ceq $pin -and $proc.PID -eq $build.PID -and $proc.Account -ceq "Hero$role") 'process/candidate mismatch'
    $log=Get-Content "$d/$tag-$role-LogOutput.log" -Raw
    $line=@([regex]::Matches($log,"COLLECTIBLE QA state [^\r\n]* pid=$($proc.PID) [^\r\n]*map=1301 [^\r\n]*"))[-1].Value
    $flag=($role -ceq 'Host').ToString()
    Require ($line -cmatch "item=23204 count=$count .*building=11 .*exact=True picked=$flag pills=$count ") "$tag $role native state"
    $view=@([regex]::Matches($log,"STASH VIEW role=$role [^\r\n]*"))[-1].Value
    Require ($view -cmatch "campaign=$campaign session=([0-9a-f]{32}) connected=True revision=$revision rows=$([int]($revision -eq 2)) fault=\s*$") "$tag $role view"
    $session=$Matches[1]
    $shot="$dir/collectible-qa-$tag-$($build.PID).png"
    Require ((Get-Item -LiteralPath $shot).Length -gt 1024) 'no screenshot'
    CheckFrame $shot
    $slot=@(ReadJson "$dir/slot.json")
    Require ($slot.Count -eq 16 -and @($slot.File|Sort-Object -Unique).Count -eq 16) 'incomplete slot'
    $mac=ReadJson "$dir/transfer-integrity.json"
    Require ($mac.Role -ceq $role -and $mac.Campaign -ceq $campaign) 'wrong integrity namespace'
    if($role -ceq 'Host' -or $revision -gt 2){
        $file=if($role -ceq 'Host'){'deposit-ledger.bin'}else{'recipient.bin'}
        Require ($mac.Valid -eq $true -and $mac.SHA256 -ceq (Get-FileHash "$dir/$file").Hash) 'unverified receipt'
    }else{Require (!$mac.Exists) 'unexpected prior Join receipt'}
    [pscustomobject]@{PID=$proc.PID;Log=$log;Slot=$slot;Session=$session;Screenshot=$shot}
}
function SlotHash($rows){
    $names=[string[]]$rows.File
    [Array]::Sort($names,[StringComparer]::Ordinal)
    $canonical=($names|ForEach-Object {$name=$_;$h=($rows|Where-Object File -ceq $name).SHA256;"$name $h"}) -join [char]10
    $sha=[Security.Cryptography.SHA256]::Create()
    try{[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::ASCII.GetBytes($canonical))).Replace('-','')}finally{$sha.Dispose()}
}
function Journal($path){$b=[IO.File]::ReadAllBytes($path);[Text.Encoding]::ASCII.GetString($b,32,$b.Length-32).Split('|')}
function GuidAt($b,$i){([guid]::new([byte[]]$b[$i..($i+15)])).ToString('N')}
function HexAt($b,$i){[BitConverter]::ToString($b,$i,32).Replace('-','')}
$fund=ReadJson "$d/funded-migration.json"
$campaign=$fund.Campaign
$prior=Native $Before Host 1 2
$victim=Native $Before Join 0 2
$folder="$d/withdrawal-case-$Cut-C"
$w=ReadJson "$folder/witness.json"
$stop=ReadJson "$folder/stopped.json"
$id=([guid]$w.Receipt).ToString('N')
Require ($w.Point -ceq 'added-before-save' -and $w.Pills -eq 1 -and $w.PID -eq $victim.PID -and
    $stop.Candidate -ceq $pin -and $stop.Campaign -ceq $campaign -and $stop.StoppedPID -eq $victim.PID -and $stop.SurvivorPID -eq $prior.PID -and $stop.ExitCode -ne 0) 'initial real grant and cut'
Require (!(Compare-Object $victim.Slot $stop.JoinSlot -Property File,SHA256) -and !(Compare-Object $prior.Slot $stop.HostSlot -Property File,SHA256)) 'save changed before the cut'
$at=Journal "$folder/recipient.bin"
$old=[IO.File]::ReadAllBytes("$folder/ledger.bin")
Require ($at.Count -eq 8 -and $at[0] -ceq '1' -and $at[1] -ceq $id -and $at[6] -ceq 'Added' -and !$at[7] -and
    $at[3] -ceq (SlotHash $victim.Slot) -and $old.Length -eq 358 -and [BitConverter]::ToUInt32($old,0) -eq 0x03534857 -and
    $old[181] -eq 1 -and (GuidAt $old 182) -ceq $id -and (GuidAt $old 214) -ceq $at[2] -and
    (HexAt $old 230) -ceq $at[3] -and (HexAt $old 262) -ceq $at[4] -and (HexAt $old 294) -ceq $at[5]) 'legacy 0.9.6 preimage and reservation'
$originalLog=Get-Content "$folder/Join.log" -Raw
Require ([regex]::Matches($originalLog,"WITHDRAW NATIVE ADD item=23204 count=1 [^\r\n]*process=$($at[2])").Count -eq 1) 'original grant count'
$stages=@($Saved,$Reload,$Retry)
$detached="$d/qa-$Preimage-Join"
$loaded=ReadJson "$detached/build.json"
$boot=ReadJson "$d/$Preimage-Join-process-$($loaded.Attempt).json"
$closed=@(Get-ChildItem $d -Filter "$Preimage-Host-exit-*.txt")
Require ($closed.Count -eq 1 -and $closed[0].Name -cmatch '^\d+-Host-exit-(\d+)\.txt$') 'Host close is not documented'
$authoritySnapshot=ReadJson "$d/$Preimage-Host-process-$($Matches[1]).json"
$exitText=(Get-Content $closed[0].FullName -Raw).Trim()
Require ($authoritySnapshot.PID -eq $prior.PID -and $exitText -cmatch '^exit=0 utc=(\S+)$' -and
    [datetimeoffset]::Parse($Matches[1]) -lt [datetimeoffset]::Parse($boot.StartedUtc)) 'Host was not stopped before fresh Join'
$zero=Get-Content "$d/$Preimage-Join-LogOutput.log" -Raw
$native=@([regex]::Matches($zero,"COLLECTIBLE QA state [^\r\n]* pid=$($loaded.PID) [^\r\n]*map=1301 [^\r\n]*"))[-1].Value
$mac=ReadJson "$detached/transfer-integrity.json"
Require ($loaded.CandidateSHA256 -ceq $pin -and $loaded.Role -ceq 'Join' -and $boot.PID -eq $loaded.PID -and $boot.Account -ceq 'HeroJoin' -and
    $loaded.PID -ne $victim.PID -and $native -cmatch 'item=23204 count=0 .*exact=True picked=False pills=0 ' -and $zero -cnotmatch 'WITHDRAW REPLAY ARMED ' -and
    $mac.Valid -and $mac.SHA256 -ceq (Get-FileHash "$detached/recipient.bin").Hash -and $mac.SHA256 -ceq (Get-FileHash "$folder/recipient.bin").Hash -and
    !(Compare-Object $victim.Slot @(ReadJson "$detached/slot.json") -Property File,SHA256) -and
    (Get-Item "$detached/collectible-qa-$Preimage-$($loaded.PID).png").Length -gt 1024) 'fresh offline Join has no unchanged zero-pill preimage'
CheckFrame "$detached/collectible-qa-$Preimage-$($loaded.PID).png"
$previous=$null
foreach($tag in $stages){
    $revision=if($tag -ceq $Saved){3}else{4}
    $hostRead=Native $tag Host 1 $revision
    $joinRead=Native $tag Join 1 $revision
    Require ($hostRead.Session -ceq $joinRead.Session -and $hostRead.PID -ne $prior.PID -and $joinRead.PID -ne $victim.PID -and
        !(Compare-Object $hostRead.Slot $prior.Slot -Property File,SHA256)) "$tag changed Host or wrong pair"
    $body=Journal "$d/qa-$tag-Join/recipient.bin"
    $ledger=[IO.File]::ReadAllBytes("$d/qa-$tag-Host/deposit-ledger.bin")
    $phase=if($tag -ceq $Saved){2}else{3}
    $journalPhase=if($tag -ceq $Saved){'Saved'}else{'Complete'}
    Require ($body.Count -eq 9 -and $body[0] -ceq '2' -and ($body[1..5] -join '/') -ceq ($at[1..5] -join '/') -and
        $body[6] -ceq $journalPhase -and $body[7] -ceq (SlotHash $joinRead.Slot) -and $body[7] -cne $at[3] -and
        $body[8] -cmatch '^[0-9a-f]{32}$' -and $body[8] -cne $at[2]) "$tag recipient immutable fields or complete native save"
    $length=if($phase -eq 2){406}else{422}
    Require ($ledger.Length -eq $length -and [BitConverter]::ToUInt32($ledger,0) -eq 0x04534857 -and $ledger[181] -eq $phase -and
        [Convert]::ToBase64String($ledger,182,144) -ceq [Convert]::ToBase64String($old,182,144) -and
        (HexAt $ledger 326) -ceq $body[7] -and (GuidAt $ledger ($length-48)) -ceq $body[8]) "$tag Host ledger"
    if($tag -ceq $Saved){
        Require ($joinRead.PID -eq $loaded.PID) 'grant recipient was not the process observed with zero pills'
        $authority=$hostRead.PID
        $replay=$body[8]
        Require ($joinRead.Log -cmatch "WITHDRAW REPLAY PREIMAGE id=$id origin=$($at[2]) process=$replay slot=$($at[3]) bag=$($at[4])" -and
            [regex]::Matches($joinRead.Log,"WITHDRAW REPLAY ARMED id=$id ").Count -eq 1 -and
            [regex]::Matches($joinRead.Log,"WITHDRAW NATIVE ADD item=23204 count=1 [^\r\n]*process=$replay").Count -eq 1 -and
            $hostRead.Log -cmatch "WITHDRAW REPLAY AUTHORIZED id=$id origin=$($at[2]) process=$replay available=0 reserved=1") 'missing bounded replay/readback'
        $writer=$joinRead.PID
    }else{
        Require ($hostRead.PID -eq $authority -and $joinRead.PID -ne $writer -and $body[8] -ceq $replay -and $joinRead.Log -cnotmatch 'WITHDRAW NATIVE ADD|WITHDRAW REPLAY ARMED' -and
            $hostRead.Log -cmatch "WITHDRAW FINALIZED id=$id fresh=([a-f0-9]{32}) available=0 reserved=0 finalized=1 revision=4") 'missing distinct fresh finalization'
        Require (!(Compare-Object $previous.Slot $joinRead.Slot -Property File,SHA256)) 'repeated write to recipient slot'
    }
    if($tag -ceq $Retry){
        Require ($joinRead.PID -eq $previous.PID -and $joinRead.Log.StartsWith($previous.Log,[StringComparison]::Ordinal) -and
            $joinRead.Log.Substring($previous.Log.Length) -cmatch 'WITHDRAW REFUSED ' -and
            (Get-FileHash "$d/qa-$tag-Join/recipient.bin").Hash -ceq (Get-FileHash "$d/qa-$Reload-Join/recipient.bin").Hash -and
            (Get-FileHash "$d/qa-$tag-Host/deposit-ledger.bin").Hash -ceq (Get-FileHash "$d/qa-$Reload-Host/deposit-ledger.bin").Hash) 'unproven retry'
    }
    $previous=$joinRead
}
[pscustomobject]@{Result='PASS';Case='C';Candidate=$pin;Receipt=$id;Origin=$at[2];Replay=$replay;Before=$Before;Cut=$Cut;Saved=$Saved;
    Preimage=$Preimage;NativeJoinBeforeReplay=0;Fresh=$Reload;Retry=$Retry;OriginalJoinPID=$victim.PID;ReplayJoinPID=$writer;FreshJoinPID=$previous.PID;NativeHost=1;NativeJoin=1;
    Available=0;Reserved=0;Finalized=1;HostScreenshot=$hostRead.Screenshot;JoinScreenshot=$joinRead.Screenshot}
