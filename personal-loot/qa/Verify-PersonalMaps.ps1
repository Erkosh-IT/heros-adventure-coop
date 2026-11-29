param([Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Together,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Apart,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Rejoined)
$ErrorActionPreference='Stop'
$dir=Join-Path (Resolve-Path $Run) results
$pin='D26F4D9B0A098BA1BF9164A8F01FA1F3114B82D8B465CB4F7D79769018976D4E'
if(!([int]$Together -lt [int]$Apart -and [int]$Apart -lt [int]$Rejoined)){throw 'Captures out of order'}
function Capture($tag,$role){
    $base="$dir/qa-$tag-$role"
    $b=Get-Content "$base/build.json" -Raw|ConvertFrom-Json
    $p=Get-Content "$dir/$tag-$role-process-$($b.Attempt).json" -Raw|ConvertFrom-Json
    $log=[IO.File]::ReadAllText("$dir/$tag-$role-LogOutput.log")
    if($b.Tag -cne $tag -or $b.CandidateSHA256 -cne $pin -or $p.PID -ne $b.PID -or
       $b.Role -cne $role -or $p.Profile -cne "C:\Users\Hero$role" -or $p.Account -cne "Hero$role" -or
       !$log.Contains('PERSONAL LOOT native local interactions') -or $log.Contains('CHARACTER DISABLED')){
        throw "Wrong or disabled game $tag $role"
    }
    $files=@((Get-Content "$base/slot.json" -Raw|ConvertFrom-Json)|Sort-Object File)
    if($files.Count -ne 16 -or @($files.File|Select-Object -Unique).Count -ne 16 -or
       @($files|Where-Object {$_.File -cnotmatch '^SaveObject[A-Za-z]+\.save$' -or $_.SHA256 -cnotmatch '^[0-9A-F]{64}$'}).Count){
        throw "Incomplete manual slot manifest $tag $role"
    }
    [pscustomobject]@{ID=$p.PID;Attempt=$b.Attempt;Started=$p.StartedUtc;Log=$log;Files=$files}
}
function Delta($old,$new){
    if($new.ID -ne $old.ID -or $new.Started -cne $old.Started -or !$new.Log.StartsWith($old.Log,[StringComparison]::Ordinal)){
        throw 'Expected same continuous process log'
    }
    $new.Log.Substring($old.Log.Length)
}
function ForestBag($text,$id){
    $matches=[regex]::Matches($text,"COLLECTIBLE QA state utc=\S+ pid=$id frame=\d+ map=1400 grid=\([^)]+\) item=27103 count=(\d+) story=False control=True building=6 name=guanmu2_34_5 exact=True picked=(True|False) pills=(\d+) centipedes=(\d+)")
    if(!$matches.Count){throw "Missing native bush & bag readback for $id"}
    $last=$matches[$matches.Count-1]
    if($last.Groups[1].Value -cne '1' -or $last.Groups[2].Value -cne 'True' -or $last.Groups[4].Value -cne '1'){throw 'Bush progression differs'}
    [pscustomobject]@{Centipedes=1;Pills=[int]$last.Groups[3].Value;BushPicked=$true}
}
function Visible($log){
    $last=[regex]::Matches($log,'CHARACTER (CREATED|CLEANED) gen=(\d+) map=(\d+) object=(-?\d+)')
    if(!$last.Count){throw 'No puppet lifetime witnessed'}
    $actor=$last[$last.Count-1]
    if($actor.Groups[1].Value -cne 'CREATED' -or $actor.Groups[3].Value -cne '1400' -or
       $log.Substring($actor.Index) -notmatch "CHARACTER POSE gen=$($actor.Groups[2].Value) map=1400 pose=(idle|walk)"){
        throw 'Expected active forest character and matching animation'
    }
    $actor
}
$rows=foreach($role in 'Host','Join'){
    $start=Capture $Together $role
    $split=Capture $Apart $role
    $end=Capture $Rejoined $role
    $prior=Visible $start.Log
    $bag=ForestBag $start.Log $start.ID
    $diff=Delta $start $split
    $gen=$prior.Groups[2].Value;$obj=$prior.Groups[4].Value
    $clean=[regex]::Match($diff,"CHARACTER CLEANED gen=$gen map=1400 object=$obj\b")
    if(!$clean.Success -or $diff.Substring($clean.Index) -match 'CHARACTER CREATED'){throw "$role mismatch failed to clear the original character"}
    if($role -ceq 'Host'){
        if($diff -notmatch 'FIXTURE SCENE source=1400 destination=1100 battle=false checkExploreExp=false singleUse=true' -or
           $diff -notmatch 'FIXTURE (?:ROAMING map=1100|STOP native story or battle reached on map=1100)' -or
           $end.ID -eq $split.ID -or $end.Attempt -le $split.Attempt -or
           [datetimeoffset]::Parse($end.Started) -le [datetimeoffset]::Parse($start.Started)){
            throw 'Missing completed native map transition and fresh Host process'
        }
        $reconnect=$end.Log
    }else{
        if($diff -notmatch 'reason=remote unavailable on this map'){throw 'Join did not clear unavailable peer'}
        $null=ForestBag $diff $split.ID
        $reconnect=Delta $split $end
    }
    $null=Visible $reconnect
    $after=ForestBag $reconnect $end.ID
    if($after.Pills -ne $bag.Pills -or $reconnect -match 'COLLECTIBLE QA before-mark [^\r\n]*map=1400 building=6'){
        throw "$role native inventory or collected state changed on reconnect"
    }
    foreach($other in $split,$end){
        if(Compare-Object $start.Files $other.Files -Property File,SHA256){throw "$role manual slot changed during separation/reconnect"}
    }
    [pscustomobject]@{Role=$role;BeforePID=$start.ID;RejoinedPID=$end.ID;Before=$bag;After=$after;SlotMembers=$start.Files.Count}
}
if($rows[0].BeforePID -eq $rows[1].BeforePID -or $rows[0].RejoinedPID -eq $rows[1].RejoinedPID){throw 'Distinct games required'}
[pscustomobject]@{Result='PASS';SHA256=$pin;Together=$Together;Apart=$Apart;Rejoined=$Rejoined
    HostMapDuringSplit=1100;JoinMapDuringSplit=1400;BothPuppetsCleared=$true;BothPuppetsRecreated=$true;Roles=@($rows)}
