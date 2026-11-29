param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash,
      [ValidateSet('Integration','Release')][string]$Tier='Integration')
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$source=Get-Content "$b/npc99-index.json" -Raw|ConvertFrom-Json
if($source.Candidate -cne $CandidateHash){throw 'Wrong candidate in native evidence index'}
function Must($condition,$text){if(!$condition){throw $text}}
function ReadRole($tag,$role){
    Must ($tag -cmatch '^\d{3}$') 'Absent native observation tag'
    $path="$b/npc99-$tag-$role"
    $v=Get-Content "$path/readback.json" -Raw|ConvertFrom-Json
    Must ($v.Role -ceq $role -and $v.Candidate -ceq $CandidateHash -and $v.PID -gt 0 -and $v.Frame -gt 0 -and
        $v.Nonce -cmatch '^[a-f0-9]{32}$') 'Wrong native role or candidate'
    $png=[IO.File]::ReadAllBytes("$path/screen.png")
    Must ($png.Length -gt 1024 -and $png[0] -eq 137 -and $png[1] -eq 80) 'Missing game screenshot'
    $rows=Get-Content "$path/slot.json" -Raw|ConvertFrom-Json
    Must ($rows.Count -eq 16 -and @($rows.File|Sort-Object -Unique).Count -eq 16) 'Missing native slot members'
    Must (Select-String -Path "$path/BepInEx.log" -SimpleMatch -Pattern "NPC99 OBSERVED role=$role frame=$($v.Frame) nonce=$($v.Nonce)" -Quiet) 'No native-bound observation'
    return $v
}
function Paired($a,$b){Must ($a.PID -ne $b.PID -and $a.Campaign -ceq $b.Campaign -and $a.Panel.Ready -and $b.Panel.Ready) 'Expected two connected games'}
function SameNPC($a,$b){
    foreach($sample in $a,$b){
        $local=@($sample.Native.Npcs|Where-Object {$_.Template -eq $source.Template})
        Must ($local.Count -eq 1 -and $local[0].Id -eq $sample.Native.Target.Id -and $local[0].Name -ceq $sample.Native.Target.Name) 'Target does not identify a unique native resident'
    }
    Must ($a.Native.Map -eq $b.Native.Map -and $a.Native.Target.Template -eq $source.Template -and $a.Native.Target.Template -eq $b.Native.Target.Template -and
          $a.Native.Target.Id -eq $b.Native.Target.Id -and $a.Native.Target.Name -ceq $b.Native.Target.Name) 'NPC/map differs'
}
$cases=[ordered]@{}
foreach($role in 'Host','Join'){
    $case=$source.$role
    $peer=if($role -ceq 'Host'){'Join'}else{'Host'}
    $open=ReadRole $case.Open $role;$free=ReadRole $case.Open $peer;Paired $open $free
    $greeting=$null;$firstGreeting=$null
    for($stage=[int]$source.Arrival+1;$stage -le [int]$case.Open;$stage++){
        $tag='{0:D3}' -f $stage
        if(!(Test-Path "$b/npc99-$tag-$role/readback.json")){continue}
        $snapshot=ReadRole $tag $role
        if($snapshot.Native.Greeting -and $snapshot.Native.Target.Template -eq $source.Template){$greeting=$snapshot;$firstGreeting=$tag;break}
    }
    Must ($greeting.Native.Greeting -and $greeting.Native.Target.Template -eq $source.Template -and
          @($greeting.Native.Words|Where-Object {$_ -and $_.Trim()}).Count -gt 0 -and
          $greeting.Panel.DialogueOwnsInput -and !$greeting.Panel.Visible) 'Stock greeting text or local input suppression missing'
    Must ([int]$source.Arrival -lt [int]$firstGreeting -and [int]$firstGreeting -lt [int]$case.Open -and
          [int]$case.Open -lt [int]$case.Moved -and [int]$case.Moved -lt [int]$case.Closed -and
          $greeting.PID -eq $open.PID -and $greeting.Frame -lt $open.Frame) 'Initial greeting, options, movement, and close are out of order'
    Must ($open.Native.Interactive -and $open.Native.Dialogue -and !$free.Native.Dialogue -and $free.Native.Control -and
          $open.Native.Words.Count -gt 0 -and $open.Native.Target.Template -eq $source.Template -and !$open.Panel.Visible -and $open.Panel.DialogueOwnsInput) 'Leaked dialogue or stash surface'
    $localTargets=@($open.Native.Npcs|Where-Object {$_.Template -eq $source.Template -and $_.Id -eq $open.Native.Target.Id -and $_.Name -ceq $open.Native.Target.Name})
    Must ($localTargets.Count -eq 1 -and $open.Native.Target.Id -eq $source.Template) 'Unproven unique local actor'
    $beforeChoice=ReadRole $case.ChoiceFrom $role;$afterChoice=ReadRole $case.ChoiceTo $role
    $choicePeerBefore=ReadRole $case.ChoiceFrom $peer;$choicePeerAfter=ReadRole $case.ChoiceTo $peer
    Must ($case.ChoiceText -and @($beforeChoice.Native.Options|Where-Object {$_.Text -ceq $case.ChoiceText -and $_.Interactable}).Count -eq 1 -and
          $afterChoice.Native.Selections -gt $beforeChoice.Native.Selections -and $choicePeerBefore.Native.Selections -eq $choicePeerAfter.Native.Selections) 'No separate native option dispatch'
    Must (!$afterChoice.Native.Control -and !$afterChoice.Panel.Visible -and $afterChoice.Panel.DialogueOwnsInput) 'Local stash retained input or remained visible over the native preview'
    $walk=& "$PSScriptRoot/../runtime/Verify-DialogueWalk.ps1" -Run $r -Talker $role -Before $case.Open -After $case.Moved -RequireAnimation
    $shortcut=$false
    for($stage=[int]$case.Open+1;$stage -le [int]$case.Moved;$stage++){
        $tag='{0:D3}' -f $stage
        if((Get-Content "$r/commands/$tag.txt") -ccontains "$role npc99 stashkey"){
            $panel=(ReadRole $tag $role).Panel
            Must (!$panel.Open -and !$panel.Visible -and $panel.DialogueOwnsInput) 'Stash shortcut opened a panel during ordinary dialogue'
            $shortcut=$true
        }
    }
    Must $shortcut "No real stash shortcut during $role native dialogue"
    $close=ReadRole $case.Closed $role;$other=ReadRole $case.Closed $peer;Paired $close $other
    Must (!$close.Native.Dialogue -and $close.Native.Control -and !$close.Panel.DialogueOwnsInput -and $close.Panel.Visible -and $close.Native.Closes -gt $open.Native.Closes -and $other.Native.Control -and !$other.Native.Dialogue) 'Conversation did not end locally or stash controls did not return'
    $cases[$role]=@{Movement=$walk;Greeting=$firstGreeting;Text=$greeting.Native.Words;Open=$case.Open;Closed=$case.Closed;Option=$case.ChoiceText;OptionCount=$open.Native.Options.Count}
}
$bothHost=ReadRole $source.Both Host;$bothJoin=ReadRole $source.Both Join
Paired $bothHost $bothJoin;SameNPC $bothHost $bothJoin
Must ($bothHost.Native.Interactive -and $bothJoin.Native.Interactive) 'No simultaneous independent NPC menus'
$h=ReadRole $source.OnlyJoin Host;$j=ReadRole $source.OnlyJoin Join
Must (!$h.Native.Dialogue -and $h.Native.Control -and $j.Native.Interactive) 'Closing Host dialogue affected Join'
$choice=ReadRole $source.Choice $source.ChoiceRole
$baseline=ReadRole $source.BeforeChoice $source.ChoiceRole
Must ($choice.Native.Selections -gt $baseline.Native.Selections) 'A native option was not selected'
$caseOther=if($source.ChoiceRole -ceq 'Host'){'Join'}else{'Host'}
$pre=ReadRole $source.BeforeChoice $caseOther;$post=ReadRole $source.Choice $caseOther
Must ($pre.Native.Selections -eq $post.Native.Selections -and $pre.Native.Faction -eq $post.Native.Faction -and $pre.Native.Pills -eq $post.Native.Pills) 'Peer choice/eligible state changed'
$report=[ordered]@{Status='PASS';Tier=$Tier;Candidate=$CandidateHash;Roles=$cases;Simultaneous=$source.Both}
& "$PSScriptRoot/../native/Verify-OwnSave.ps1" -Run $r -CandidateHash $CandidateHash -Before $source.Arrival -After $source.After -ContactsOnly
if($Tier -eq 'Release'){
    $recovery=Get-Content "$b/npc99-recovery-index.json" -Raw|ConvertFrom-Json
    Must ($recovery.Status -ceq 'PASS' -and $recovery.Candidate -ceq $CandidateHash) 'Incomplete persistence/reconnect trial'
    & "$PSScriptRoot/../native/Verify-OwnSave.ps1" -Run $r -CandidateHash $CandidateHash -Before $source.Arrival -After $source.After -Saved $recovery.Saved -Reloaded $recovery.Reloaded
    & "$PSScriptRoot/Verify-Map99.ps1" -Run $r -CandidateHash $CandidateHash
    & "$PSScriptRoot/../regression/Verify-J.ps1" -Run $r -CandidateHash $CandidateHash
    & "$PSScriptRoot/../regression/Withdraw-AfterJ.ps1" -Run $r -CandidateHash $CandidateHash -VerifyRecorded
    Must ((Get-Content "$b/done.txt" -Raw).Trim() -ceq 'finished') 'Missing normal shutdown'
    $last=Get-ChildItem "$r/commands" -File -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
    Must ((Get-Content $last.FullName -Raw).Trim() -ceq 'Host end') 'Need final explicit shutdown operation'
    foreach($role in 'Host','Join'){
        $record=@(Get-ChildItem $b -File -Filter "$($last.BaseName)-$role-process-*.json")
        Must ($record.Count -eq 1) "Missing final $role process binding"
        $identity=Get-Content $record[0].FullName -Raw|ConvertFrom-Json
        $exit=Get-Content "$b/$($last.BaseName)-$role-exit-$($identity.Attempt).txt" -Raw
        Must ($identity.Account -ceq "Hero$role" -and $identity.Profile -ceq "C:\Users\Hero$role" -and $identity.PID -gt 0 -and $exit -cmatch '^exit=0 utc=') "$role exit not verified"
    }
}
$report|ConvertTo-Json -Depth 6|Set-Content "$b/npc99-$Tier-verdict.json" -Encoding utf8
"PASS $Tier verified independent native NPC interactions $b"
