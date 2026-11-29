[CmdletBinding(DefaultParameterSetName='Save')]
param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$CandidateHash,
      [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,[Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After,
      [Parameter(ParameterSetName='Save',Mandatory)][ValidatePattern('^\d{3}$')][string]$Saved,[Parameter(ParameterSetName='Save',Mandatory)][ValidatePattern('^\d{3}$')][string]$Reloaded,[Parameter(ParameterSetName='Contacts',Mandatory)][switch]$ContactsOnly)
$ErrorActionPreference='Stop'
$r=(Resolve-Path -LiteralPath $Run).Path;$results="$r/results"
function Need($pass,$why){if(!$pass){throw $why}}
Need ([int]$Before -lt [int]$After) 'Contact stages out of order'
if(!$ContactsOnly){Need ([int]$After -lt [int]$Saved -and [int]$Saved -lt [int]$Reloaded) 'Save stages out of order'}
$expected=@('SaveObjectAchievement','SaveObjectAuction','SaveObjectBountyHunter','SaveObjectDynamicData','SaveObjectFaction','SaveObjectGame','SaveObjectGameCharacter','SaveObjectGameTime','SaveObjectMapManager','SaveObjectNews','SaveObjectPagoda','SaveObjectPlayerTeam','SaveObjectRandomBattle','SaveObjectSchedulData','SaveObjectStory','SaveObjectTouristData')|ForEach-Object {$_+'.save'}
$fields='TagDigest','GraphDigest','FactionDigest','RelationDigest'
$campaign=$null;$verdict=[ordered]@{Status='UNVERIFIED';Candidate=$CandidateHash;Before=$Before;After=$After;Saved=$Saved;Reloaded=$Reloaded;Roles=@{}}
function Row($t,$role,$talking=$false){
 $dir="$results/npc99-$t-$role"
 Need ((Get-Content "$results/$t.status" -Raw).Trim() -ceq 'OK') "Incomplete stage $t"
 $v=Get-Content "$dir/readback.json" -Raw|ConvertFrom-Json
 $log=Get-Content "$dir/BepInEx.log" -Raw
 Need ($v.Candidate -ceq $CandidateHash -and $v.Role -ceq $role -and $v.PID -gt 0 -and $v.Nonce -cmatch '^[0-9a-f]{32}$' -and $v.Campaign -cmatch '^[0-9a-f]{32}$') "Wrong source $t $role"
 if(!$script:campaign){$script:campaign=$v.Campaign}
 Need ($v.Campaign -ceq $script:campaign -and $log.Contains("NPC99 QA READY role=$role pid=$($v.PID) pin=$CandidateHash") -and $log.Contains("NPC99 OBSERVED role=$role frame=$($v.Frame) nonce=$($v.Nonce)")) "Unbound readback $t $role"
 Need ($v.Native.Map -eq 20310 -and $v.Personal.Map -eq 20310 -and !$v.Native.Story -and $v.Native.Roaming -eq $true) "Not roaming in the audited shop $t $role"
 if($talking){
    Need ($v.Native.Control -eq $false -and $v.Native.Dialogue -and $v.Native.Greeting -and $v.Native.Target.Template -eq 20047 -and @($v.Native.Bubbles|Where-Object {$_.Text -and !$_.Auto}).Count -eq 1) "Expected original stock merchant greeting $t $role"
 }else{Need ($v.Native.Control -eq $true -and !$v.Native.Dialogue) "Expected locally free native player $t $role"}
 # The panel has no bag readback after travel until the destination save is loaded.
 Need ($v.Panel.Role -ceq $role -and $null -ne $v.Native.Pills -and !$v.Panel.Pending) "Missing native bag or unexpected transaction $t $role"
 if($null -ne $v.Panel.Local){Need ($v.Panel.Local -eq $v.Native.Pills) "Panel and native bag disagree $t $role"}
 Need ($v.Personal.TagRows -gt 0 -and $v.Personal.GraphRows -gt 0 -and $v.Personal.RelationRows -gt 0 -and $v.Personal.FactionRows -gt 0 -and $v.Personal.Loyalty -eq $v.Native.Faction) "Missing owner state $t $role"
 foreach($field in $fields){Need ($v.Personal.$field -cmatch '^[0-9A-F]{64}$') "Missing $field at $t $role"}
 $actors=@($v.Native.Npcs|Where-Object Template -eq 20047)
 Need ($actors.Count -eq 1 -and $actors[0].Id -gt 0) "Missing genuine local shopkeeper $t $role"
 $s=Get-Content "$dir/slot.json" -Raw|ConvertFrom-Json
 Need ($s.Count -eq $expected.Count -and !(Compare-Object $expected $s.File)) "Wrong native file set $t $role"
 $lines=foreach($f in $expected){
    $m=@($s|Where-Object File -ceq $f)
    Need ($m.Count -eq 1 -and $m[0].SHA256 -cmatch '^[0-9A-F]{64}$' -and $m[0].Bytes -ge 16 -and $m[0].Bytes -le 8MB) "Bad native member $t $role $f"
    "$f $($m[0].SHA256)"
 }
 $sha=[Security.Cryptography.SHA256]::Create();try{$digest=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::ASCII.GetBytes(($lines -join [char]10)))).Replace('-','')}finally{$sha.Dispose()}
 [pscustomobject]@{V=$v;Slot=$s;Digest=$digest;Log=$log;NPC=$actors[0].Id}
}
try{
 $first=@{};$verdict.Contacts=@{}
 $verdict.GraphChanges=@()
 $lastGraph=@{}
 for($n=[int]$Before;$n -le [int]$After;$n++){
    $tag='{0:000}' -f $n
    foreach($side in 'Host','Join'){
        $path="$results/npc99-$tag-$side/readback.json"
        if(!(Test-Path -LiteralPath $path)){continue}
        $v=Get-Content $path -Raw|ConvertFrom-Json
        if($v.Candidate -cne $CandidateHash){continue}
        if($lastGraph.ContainsKey($side) -and $lastGraph[$side] -cne $v.Personal.GraphDigest){
            $verdict.GraphChanges+=@{Role=$side;Stage=$tag;Previous=$lastGraph[$side];Current=$v.Personal.GraphDigest;Rows=$v.Personal.GraphRows}
        }
        $lastGraph[$side]=$v.Personal.GraphDigest
        if($first.ContainsKey($side) -or !$v.Native.Greeting){continue}
        $first[$side]=$tag
    }
 }
 Need ($first.ContainsKey('Host') -and $first.ContainsKey('Join') -and [int]$first.Host -lt [int]$first.Join) 'Missing ordered first merchant greetings'
 foreach($side in 'Host','Join'){
    $peer=if($side -ceq 'Host'){'Join'}else{'Host'}
    $at=$first[$side];$prev='{0:000}' -f ([int]$at-1)
    $prior=Row $prev $side;$active=Row $at $side $true;$peerPrior=Row $prev $peer;$peerNow=Row $at $peer
    Need ($active.V.PID -ne $peerNow.V.PID -and $active.Digest -cne $peerNow.Digest) "Contact belongs to indistinguishable clients $at"
    foreach($pair in @(@($prior,$active),@($peerPrior,$peerNow))){
        $a,$b=$pair
        Need ($a.V.PID -eq $b.V.PID -and $a.V.Frame -lt $b.V.Frame -and $a.V.Native.Pills -eq $b.V.Native.Pills -and $a.Digest -ceq $b.Digest) "Invalid contact interval $at"
        foreach($f in 'TagDigest','GraphDigest','FactionDigest'){Need ($a.V.Personal.$f -ceq $b.V.Personal.$f) "Native $f changed on first greeting $at"}
    }
    Need ($active.V.Personal.RelationDigest -cne $prior.V.Personal.RelationDigest -and $active.V.Personal.RelationRows -gt $prior.V.Personal.RelationRows) "Missing $side first-contact native relationship change"
    Need ($peerNow.V.Personal.RelationDigest -ceq $peerPrior.V.Personal.RelationDigest -and $peerNow.V.Personal.RelationRows -eq $peerPrior.V.Personal.RelationRows) "Unrelated $peer relation changed at $at"
    $verdict.Contacts[$side]=@{Before=$prev;Greeting=$at;From=$prior.V.Personal.RelationDigest;To=$active.V.Personal.RelationDigest;Peer=$peerNow.V.Personal.RelationDigest;RowsBefore=$prior.V.Personal.RelationRows;RowsAfter=$active.V.Personal.RelationRows}
 }
 if($ContactsOnly){$verdict.Status='PASS'; "PASS independent first-contact native relationship changes";return}
 foreach($side in 'Host','Join'){
    $start=Row $Before $side;$end=Row $After $side;$writer=Row $Saved $side;$fresh=Row $Reloaded $side
    Need ($start.V.PID -eq $end.V.PID -and $end.V.PID -eq $writer.V.PID -and $fresh.V.PID -ne $writer.V.PID -and $start.V.Frame -lt $end.V.Frame -and $end.V.Frame -lt $writer.V.Frame) "Wrong native writer/reader for $side"
    Need ($end.Digest -ceq $start.Digest -and $writer.Digest -cne $end.Digest -and $writer.Digest -ceq $fresh.Digest -and !(Compare-Object $writer.Slot $fresh.Slot -Property File,Bytes,SHA256)) "Save boundaries differ $side"
    $new=@(foreach($m in $writer.Slot){if($m.SHA256 -cne ($end.Slot|Where-Object File -ceq $m.File).SHA256){$m.File}})
    foreach($name in $expected){if($name -cne 'SaveObjectRandomBattle.save'){Need ($name -cin $new) "Incomplete native Save0 $side $name"}}
    $want=if($side -ceq 'Host'){2}else{0}
    foreach($state in $start,$end,$writer,$fresh){
        Need ($state.V.Native.Pills -eq $want -and $state.NPC -eq $start.NPC -and $state.V.Panel.Revision -eq $start.V.Panel.Revision -and $state.V.Panel.Available -eq $start.V.Panel.Available -and $state.V.Panel.Reserved -eq $start.V.Panel.Reserved) "Different actor/bag/stash $side"
        foreach($f in 'TagDigest','FactionDigest'){Need ($state.V.Personal.$f -ceq $start.V.Personal.$f) "Native $f changed for $side"}
    }
    Need ($start.V.Personal.RelationDigest -ceq $verdict.Contacts[$side].From -and $end.V.Personal.RelationDigest -ceq $verdict.Contacts[$side].To) "Contact state missing at beginning/end for $side"
    foreach($state in $writer,$fresh){foreach($f in $fields){Need ($state.V.Personal.$f -ceq $end.V.Personal.$f) "Personal $f did not persist for $side"}}
    $party=($writer.Slot|Where-Object File -ceq 'SaveObjectPlayerTeam.save').SHA256
    Need ($fresh.Log.Contains("DEPOSIT SELECT manual=True map=20310 path=Save0") -and $fresh.Log.Contains("slot=$($writer.Digest) team=$party") -and $fresh.Log -cmatch "STASH98 LOADED process=([a-f0-9]{32}) slot=$($writer.Digest) pills=$want bag=([A-F0-9]{64})") "Independent decoded native bag/shophouse load missing for $side"
    $verdict.Roles[$side]=[ordered]@{Writer=$writer.V.PID;Reader=$fresh.V.PID;Pills=$want;NativeNPC=$start.NPC;Party=$party;Digest=$writer.Digest;Previous=$end.Digest;Rewritten=$new;Story=$fresh.V.Personal.GraphDigest;Tags=$fresh.V.Personal.TagDigest;Faction=$fresh.V.Personal.FactionDigest;Relations=$fresh.V.Personal.RelationDigest}
 }
 Need ($verdict.Roles.Host.Party -cne $verdict.Roles.Join.Party -and $verdict.Roles.Host.Writer -ne $verdict.Roles.Join.Writer -and $verdict.Roles.Host.Reader -ne $verdict.Roles.Join.Reader) 'Cross-role save isolation failed'
 $verdict.Status='PASS'
 "PASS both native story/relationship/faction fingerprints, distinct inventories, complete Save0 and fresh native reads $results"
}catch{$verdict.Status='FAIL';$verdict.Error=$_.Exception.Message;throw}
finally{$name=if($ContactsOnly){"contact99-$Before-$After.json"}else{"own-save99-$Before-$Reloaded.json"};$verdict|ConvertTo-Json -Depth 6|Set-Content "$results/$name" -Encoding UTF8}
