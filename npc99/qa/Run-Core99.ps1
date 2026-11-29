param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash,[string]$Arrival,[string]$ResumeBoth,[string]$ResumeOnlyJoin,
      [int]$NpcMap=20310,[int]$Template=20047)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$send="$PSScriptRoot/Send99.ps1"
$index=[ordered]@{Candidate=$CandidateHash;Map=$NpcMap;Template=$Template;Host=@{};Join=@{};Status='RUNNING'}
function Journal{$index|ConvertTo-Json -Depth 6|Set-Content "$b/npc99-index.json" -Encoding utf8}
function Step([string]$lines){& $send -Run $r -Lines $lines -Wait}
function Pair([string]$actions){Step ($actions+',Host wait 2000,Host npc99 pair')}
function Read($tag,$role){Get-Content "$b/npc99-$tag-$role/readback.json" -Encoding UTF8 -Raw|ConvertFrom-Json}
function Req($x,$msg){if(!$x){throw $msg}}
function OnMap($v){$v.Candidate -ceq $CandidateHash -and $v.Native.Map -eq $NpcMap}
function HasTarget($v){(OnMap $v) -and $v.Native.Interactive -and $v.Native.Target.Template -eq $Template}
function ClickButton($role,$button){
    Req ($button -and $button.Point.Visible -and $button.Interactable) "Need visible stock button on $role"
    "$role click $($button.Point.X) $($button.Point.TopY)"
}
function Chat($role){
    $recent=Get-ChildItem $b -Directory -Filter "npc99-???-$role" | Where-Object {Test-Path "$($_.FullName)/readback.json"}|Sort-Object Name|Select-Object -Last 1
    $q=Get-Content "$($recent.FullName)/readback.json" -Raw|ConvertFrom-Json
    Req ((OnMap $q) -and $q.Native.Control -and !$q.Native.Dialogue -and !$q.Native.Story) 'Expected idle local player'
    $npc=@($q.Native.Npcs|Where-Object {$_.Template -eq $Template -and $_.Point.Visible})
    Req ($npc.Count -eq 1 -and $npc[0].Id -eq $Template) 'Need one visible native target'
    if($q.Native.Width -eq 1518 -and $q.Native.Height -eq 814 -and $NpcMap -eq 20310){
        $feetX=$npc[0].Point.X-6;$feetY=$npc[0].Point.TopY+37
        $click="$role click $feetX $feetY"
        if(($q.Native.Grid -join ',') -ceq '5,0,0'){$click="$role click 800 378,$role wait 1800,$click"}
        $t=Pair $click
    }else{$t=Pair "$role npc99 talk_$Template"}
    $v=Read $t $role
    if(!(HasTarget $v) -and !$v.Native.Greeting -and $v.Native.Control){
        $t=Pair "$role npc99 talk_$Template";$v=Read $t $role
    }
    if($v.Native.Greeting){
        Req ($v.Native.Target.Template -eq $Template -and $v.Panel.DialogueOwnsInput -and !$v.Panel.Visible -and $v.Native.Words.Count -gt 0) 'Greeting with live stock text must own input'
        if(!$index[$role].Greeting){$index[$role].Greeting=$t}else{$index[$role].RepeatGreeting=$t}
        Journal
        $t=Pair "$role key 32 130";$v=Read $t $role
    }
    Req (HasTarget $v) "No native target/option menu on $role at $t";$t
}
function CloseChat($tag,$role){
    $v=Read $tag $role
    Req (HasTarget $v) "No active menu for $role"
    Req ($v.Native.Width -eq 1518 -and $v.Native.Height -eq 814) 'Need calibrated grocery shop viewport'
    $line="$role click 580 410"
    $t=Pair $line;$z=Read $t $role
    if($z.Native.Interactive -and (HasTarget $z)){$t=Pair (ClickButton $role $z.Native.Close);$z=Read $t $role}
    Req (!$z.Native.Dialogue -and $z.Native.Control) "Native close failed $t $role";$t
}
function ChoosePreview($tag,$role){
    $v=Read $tag $role
    $button=$null
    foreach($label in 'Info','Barter','Exchange','Trade','Shop'){
        $options=@($v.Native.Options|Where-Object {$_.Interactable -and $_.Point.Visible -and $_.Text.Trim() -ieq $label})
        if($options.Count -eq 1){$button=$options[0];break}
    }
    Req ($null -ne $button) "No unique reversible information or trade preview on $role"
    $result=Pair (ClickButton $role $button)
    $changed=Read $result $role
    Req ($changed.Native.Selections -gt $v.Native.Selections) "No stock option dispatch on $role"
    $index[$role].ChoiceFrom=$tag;$index[$role].ChoiceTo=$result;$index[$role].ChoiceText=$button.Text;Journal
    # Close the local information or trade preview without choosing an item.
    $next=Pair "$role key 27 250"
    if(HasTarget (Read $next $role)){$next=CloseChat $next $role}
    Req (!(Read $next $role).Native.Dialogue -and (Read $next $role).Native.Control) "$role still in an active native UI"
    $next
}
function MoveWhileTalking($role,$tag){
    $other=if($role -ceq 'Host'){'Join'}else{'Host'}
    foreach($key in 'floor',68,87,65,83){
        $t=if($key -ceq 'floor'){Pair "$role npc99 stashkey,$other click 750 375"}else{Pair "$other key $key 550"}
        $v=Read $t $role
        Req (HasTarget $v) 'The talking player lost their native menu during ordinary peer movement'
        Req (!$v.Panel.Open -and !$v.Panel.Visible -and $v.Panel.DialogueOwnsInput) 'Stash shortcut escaped the native menu input lock'
        try{$null=& "$PSScriptRoot/../runtime/Verify-DialogueWalk.ps1" -Run $r -Talker $role -Before $tag -After $t -RequireAnimation;return $t}catch{
            $last=$_.Exception.Message
            if((Read $t $other).Native.Map -ne $NpcMap){throw 'Movement left the fixture map'}
        }
    }
    throw "Native movement and walk/idle unproved in this interval: $last"
}
try{
    if($ResumeBoth -or $ResumeOnlyJoin){
        $resume=if($ResumeBoth){$ResumeBoth}else{$ResumeOnlyJoin}
        $prior=Get-Content "$b/npc99-index.json" -Raw|ConvertFrom-Json
        Req ($prior.Status -ceq 'INCOMPLETE' -and $prior.Candidate -ceq $CandidateHash -and $prior.Map -eq $NpcMap -and $prior.Template -eq $Template) 'Need matching incomplete trial'
        $both=$prior.Both
        foreach($role in 'Host','Join'){
            $q=Read $both $role;$now=Read $resume $role
            Req ((HasTarget $q) -and $q.PID -eq $now.PID -and (OnMap $now)) 'Original paired games must still be active'
            if($ResumeOnlyJoin -and $role -ceq 'Host'){Req (!$now.Native.Dialogue -and $now.Native.Control -and $now.Panel.Visible) 'Host has not closed and returned to roaming'}
            else{Req ((HasTarget $now) -and $q.Native.Target.Id -eq $now.Native.Target.Id) 'Original native menu must be active'}
            foreach($p in $prior.$role.PSObject.Properties){$index[$role][$p.Name]=$p.Value}
            $end=[int]$prior.$role.Open
            for($n=[int]$prior.Arrival+1;$n -lt $end;$n++){
              $t='{0:D3}' -f $n
              if(!(Test-Path "$b/npc99-$t-$role/readback.json")){continue}
              $g=Read $t $role
              if($g.PID -eq $now.PID -and $g.Native.Greeting -and $g.Native.Target.Template -eq $Template){
                if($index[$role].Greeting -cne $t){$index[$role].RepeatGreeting=$index[$role].Greeting}
                $index[$role].Greeting=$t;break
              }
            }
        }
        [IO.File]::Copy("$b/npc99-index.json","$b/npc99-index-prior-$resume.json")
        $index.Arrival=$prior.Arrival;$index.Both=$both;$index.Resumed=$resume;Journal
        $both=$resume
    }else{
    if(Test-Path "$b/npc99-index.json"){throw 'Existing trial must be preserved; use fresh test lab'}
    if(!$Arrival){
        $Arrival=Pair "Host npc99 enter_$NpcMap,Join npc99 enter_$NpcMap"
    }
    foreach($role in 'Host','Join'){
        $v=Read $Arrival $role
        Req ((OnMap $v) -and $v.Native.Control -and !$v.Native.Story -and !$v.Native.Dialogue -and @($v.Native.Npcs|Where-Object Template -eq $Template).Count -eq 1) "Unproven ordinary resident for $role"
    }
    $index.Arrival=$Arrival;Journal
    foreach($role in 'Host','Join'){
        $t=Chat $role;$index[$role].Open=$t;Journal
        $m=MoveWhileTalking $role $t;$index[$role].Moved=$m;Journal
        $q=if($role -ceq 'Host'){ChoosePreview $m $role}else{CloseChat $m $role};$index[$role].Closed=$q;Journal
    }
    $first=Chat 'Join'
    $both=Chat 'Host';Req ((HasTarget (Read $both Join)) -and (HasTarget (Read $both Host))) 'Simultaneous native menus missing'
    $index.Both=$both;Journal
    }
    $only=if($ResumeOnlyJoin){$ResumeOnlyJoin}else{CloseChat $both Host};Req (HasTarget (Read $only Join)) 'Closing Host also closed Join'
    $index.OnlyJoin=$only;Journal
    $after=ChoosePreview $only Join
    $index.ChoiceRole='Join';$index.BeforeChoice=$only;$index.Choice=$index.Join.ChoiceTo
    $index.After=$after;$index.Status='CAPTURED';Journal
    & "$PSScriptRoot/Verify-NpcRun.ps1" -Run $r -CandidateHash $CandidateHash -Tier Integration
}catch{
    $index.Error=$_.Exception.Message
    if($index.Arrival){
        if($index.Status -cne 'CAPTURED'){$index.Status='INCOMPLETE'}
        Journal
    }
    throw
}
