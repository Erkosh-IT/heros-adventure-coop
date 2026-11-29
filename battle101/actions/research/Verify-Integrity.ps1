param(
    [Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][string]$Index,
    [string]$ControlsRun=$Run
)
$ErrorActionPreference='Stop'
$results=Join-Path (Resolve-Path $Run) results
$controls=Join-Path (Resolve-Path $ControlsRun) results
function ReadJson($path){ Get-Content -LiteralPath $path -Encoding UTF8 -Raw | ConvertFrom-Json }
function Json($v){ ConvertTo-Json -InputObject $v -Depth 15 -Compress }
function ObjectiveChanges($x,$y){
    foreach($key in (@($x.psobject.Properties.Name)+@($y.psobject.Properties.Name)|Sort-Object -Unique)){
        if((Json $x.$key) -cne (Json $y.$key)){[pscustomobject]@{Key=$key;Before=$x.$key;After=$y.$key}}
    }
}
$idx=ReadJson $Index
$after=if($idx.After){$idx.After}else{$idx.Final}
if(!$idx.Before -or !$after -or !$idx.Encounter){throw 'UNVERIFIED: no complete paired capture and encounter ID'}
$enc=[guid]$idx.Encounter
if($enc -eq [guid]::Empty -or $idx.HostPID -eq $idx.JoinPID){throw 'Invalid encounter identity'}
$out=[ordered]@{Encounter=$enc.ToString();Index=(Resolve-Path $Index).Path;Before=$idx.Before;After=$after;Checks=@();Controls=@{};Roles=@{}}
function Check($label,$status,$detail){$out.Checks+= [pscustomobject]@{Check=$label;Status=$status;Evidence=$detail}}
function CompareReadback($label,$a,$z){
    if($null -eq $a -or $null -eq $z){Check $label UNVERIFIED 'Missing before/after native readback';return}
    $status=if((Json $a) -ceq (Json $z)){'PASS'}else{'FAIL'}
    Check $label $status @{Before=$a;After=$z}
}
foreach($outcome in 'Win','Lose'){
    $path=Join-Path $controls "battle101-solo-$outcome.json"
    if(!(Test-Path -LiteralPath $path)){Check "solo-$outcome" UNVERIFIED $path;continue}
    $solo=ReadJson $path
    $controlBefore=ReadJson "$controls/npc99-$($solo.Before)-Host/readback.json"
    $controlAfter=ReadJson "$controls/npc99-$($solo.Result)-Host/readback.json"
    if($controlBefore.PID -ne $solo.PID -or $controlAfter.PID -ne $solo.PID){throw 'Solo control changed native process'}
    $cb=$controlBefore.Battle.Personal|ConvertFrom-Json;$ca=$controlAfter.Battle.Personal|ConvertFrom-Json
    $out.Controls[$outcome]=@{Path=$path;Outcome=$solo.NativeOutcome;Map=$solo.Map;Control=$solo.Control;Graphs=$solo.NewGraphs;Callbacks=$solo.NativeStoryEnd;ChangedRows=@(ObjectiveChanges $cb.Objectives $ca.Objectives)}
    if($solo.Status -ceq 'PASS' -and $solo.NativeOutcome -ceq $outcome -and $solo.CoopPilotEnabled -eq $false -and $solo.NativeStoryEnd -eq 1){Check "solo-$outcome" PASS $path}else{Check "solo-$outcome" FAIL $path}
}
$campaign=$null
foreach($role in 'Host','Join'){
    $beforeDir="$results/npc99-$($idx.Before)-$role";$endDir="$results/npc99-$after-$role"
    $a=ReadJson "$beforeDir/readback.json";$z=ReadJson "$endDir/readback.json"
    $start=[datetimeoffset]$a.Utc;$finish=[datetimeoffset]$z.Utc
    if($start -ge $finish -or !$a.Campaign -or ($campaign -and $campaign -cne $a.Campaign) -or $a.Campaign -cne $z.Campaign -or
        $a.Role -cne $role -or $z.Role -cne $role -or $a.PID -ne $z.PID -or $z.PID -ne $idx.($role+'PID') -or
        !$idx.Core -or $a.Candidate -cne $idx.Core -or $z.Candidate -cne $idx.Core){throw "Inconsistent $role evidence identity"}
    $campaign=$a.Campaign
    $events=@(Get-Content "$endDir/battle100.ndjson" -Encoding UTF8|ForEach-Object {$_|ConvertFrom-Json}|Where-Object {
        $_.pid -eq $a.PID -and $_.role -ceq $role -and ([datetimeoffset]$_.utc) -ge $start -and ([datetimeoffset]$_.utc) -le $finish})
    $starts=@($events|Where-Object kind -ceq battle-start)
    $ends=@($events|Where-Object kind -ceq battle-complete)
    $story=@($events|Where-Object kind -ceq story-common-battle-end)
    $leaves=@($events|Where-Object kind -ceq battle-leave)
    if($role -ceq 'Host'){
        $win=$starts.Count -eq 1 -and [guid]$starts[0].encounter -eq $enc -and $ends.Count -eq 1 -and [guid]$ends[0].encounter -eq $enc -and $ends[0].details -ceq 'Win'
        Check NativeWin $(if($win){'PASS'}else{'FAIL'}) @($ends|Select-Object utc,encounter,details)
        $ordered=$win -and $leaves.Count -eq 1 -and [guid]$leaves[0].encounter -eq $enc -and $story.Count -eq 1 -and
            ([datetimeoffset]$story[0].utc) -ge ([datetimeoffset]$ends[0].utc)
        Check NativeWinCallback $(if($ordered){'PASS'}else{'FAIL'}) @{Leaves=$leaves.Count;Callbacks=$story.Count}
        $terminal=@($events|Where-Object {$_.kind -ceq 'state' -and [guid]$_.encounter -eq $enc -and ($_.details|ConvertFrom-Json).outcome -ceq 'Win'}|ForEach-Object {$_.details})
        $clean=if($z.Battle.LastTrial){$z.Battle.LastTrial|ConvertFrom-Json}
        if($null -ne $clean.Registered -and $null -ne $clean.CounterBefore -and $clean.RegistryBefore -gt 0 -and $clean.PartyBefore -gt 0){
            $ok=!$clean.Registered -and $clean.Counter -eq $clean.CounterBefore -and $clean.Registry -eq $clean.RegistryBefore -and $clean.Party -eq $clean.PartyBefore
            Check ProjectionCleanup $(if($ok){'PASS'}else{'FAIL'}) $clean
        }else{Check ProjectionCleanup UNVERIFIED 'No aftertrial native cleanup record'}
    }else{
        $id=$enc.ToString('N')
        $match=@(Get-Content "$endDir/BepInEx.log" -Encoding UTF8|Where-Object {
            $_ -cmatch "BATTLE100 (?:REMOTE encounter=$id revision=\d+|CLOSED encounter=$id) native=(.+)$" -and $Matches[1] -cin $terminal})
        Check JoinObservedSameWin $(if($match.Count){'PASS'}else{'FAIL'}) @{MatchingTerminalPackets=$match.Count}
        Check JoinNativeCallbacks $(if(!$starts.Count -and !$ends.Count -and !$leaves.Count -and !$story.Count){'PASS'}else{'FAIL'}) @{Starts=$starts.Count;Ends=$ends.Count;Story=$story.Count;Leaves=$leaves.Count}
    }
    CompareReadback "$role registry and party" $a.Battle.Registry $z.Battle.Registry
    $x=$a.Battle.Personal|ConvertFrom-Json;$y=$z.Battle.Personal|ConvertFrom-Json
    CompareReadback "$role identity" $x.InstanceId $y.InstanceId
    CompareReadback "$role pills" $a.Native.Pills $z.Native.Pills
    CompareReadback "$role complete inventory" $a.Battle.Bag $z.Battle.Bag
    foreach($key in 'FactionDigest','RelationDigest','Loyalty'){CompareReadback "$role $key" $a.Personal.$key $z.Personal.$key}
    $graphs=@(ObjectiveChanges $x.Objectives $y.Objectives)
    $comparisons=foreach($control in 'Win','Lose'){
        $cmp=$out.Controls[$control]
        if($cmp -and $a.Native.Map -eq $cmp.Map){[pscustomobject]@{Control=$control;SameNativeMap=$true;
            MatchingChangedKeys=@($graphs|Where-Object Key -cin @($cmp.ChangedRows.Key)|ForEach-Object Key);
            AdditionalChangedKeys=@($graphs|Where-Object Key -cnotin @($cmp.ChangedRows.Key)|ForEach-Object Key)}}
    }
    $out.Roles[$role]=@{Pid=$a.PID;Paths=@($beforeDir,$endDir);Map=@($a.Native.Map,$z.Native.Map);Control=@($a.Native.Control,$z.Native.Control);
        GraphDigests=@($a.Personal.GraphDigest,$z.Personal.GraphDigest);TagDigests=@($a.Personal.TagDigest,$z.Personal.TagDigest);GraphChanges=$graphs;SameMapControlComparisons=@($comparisons)}
    $roams=$a.Native.Control -and $z.Native.Control -and !$z.Native.Dialogue -and $a.Native.Map -eq $z.Native.Map
    Check "$role roaming" $(if($roams){'PASS'}else{'FAIL'}) $out.Roles[$role].Map
}
Check PersonalQuestEligibility UNVERIFIED 'Friendly duel has no mapped, independently observed eligible/ineligible quest objective. Changed graph rows and solo controls are reported separately.'
$out.Status=if(@($out.Checks|Where-Object Status -ceq FAIL).Count){'FAIL'}elseif(@($out.Checks|Where-Object Status -ceq UNVERIFIED).Count){'UNVERIFIED'}else{'PASS'}
$out|ConvertTo-Json -Depth 16
if($out.Status -eq 'FAIL'){exit 1}
if($out.Status -eq 'UNVERIFIED'){exit 2}
