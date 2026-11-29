param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Candidate,
      [Parameter(Mandatory)][ValidatePattern('^[0-9]{3}$')][string]$Before,
      [Parameter(Mandatory)][ValidatePattern('^[0-9]{3}$')][string]$After)
$ErrorActionPreference='Stop'
$r=Join-Path (Resolve-Path $Run).Path 'results'
$record=[ordered]@{Candidate=$Candidate;Before=$Before;After=$After;Profiles=[ordered]@{}}
foreach($role in 'Host','Join'){
    $pre=Get-Content -Encoding UTF8 -Raw "$r/npc99-$Before-$role/readback.json"|ConvertFrom-Json
    $post=Get-Content -Encoding UTF8 -Raw "$r/npc99-$After-$role/readback.json"|ConvertFrom-Json
    if($pre.Role -cne $role -or $post.Role -cne $role -or $pre.Candidate -cne $Candidate -or $post.Candidate -cne $Candidate -or $pre.PID -ne $post.PID -or $pre.Campaign -cne $post.Campaign){throw "Incomparable $role pair"}
    $a=$pre.Battle.Personal|ConvertFrom-Json
    $b=$post.Battle.Personal|ConvertFrom-Json
    if(!$a.Objectives -or !$b.Objectives -or $a.Pid -ne $pre.PID -or $b.Pid -ne $post.PID -or $a.InstanceId -ne $b.InstanceId){throw "Missing native $role graph or character identity"}
    $rows=@()
    $names=@(@($a.Objectives.PSObject.Properties.Name)+@($b.Objectives.PSObject.Properties.Name)|Sort-Object -Unique)
    foreach($key in $names){
        if($a.Objectives.$key -cne $b.Objectives.$key){$rows+=@([ordered]@{Graph=$key;Before=$a.Objectives.$key;After=$b.Objectives.$key})}
    }
    $record.Profiles[$role]=[ordered]@{
        PID=$pre.PID;NativeCharacter=$a.InstanceId;ObjectiveRowsBefore=@($a.Objectives.PSObject.Properties).Count
        ObjectiveRowsAfter=@($b.Objectives.PSObject.Properties).Count;ObservedObjectiveChanges=$rows
        FullGraphDigestChanged=$pre.Personal.GraphDigest -cne $post.Personal.GraphDigest
        TagsChanged=$pre.Personal.TagDigest -cne $post.Personal.TagDigest
        FactionChanged=$pre.Personal.FactionDigest -cne $post.Personal.FactionDigest
        RelationshipChanged=$pre.Personal.RelationDigest -cne $post.Personal.RelationDigest
        Pills=@($pre.Native.Pills,$post.Native.Pills);HP=@($a.CurHp,$b.CurHp);EP=@($a.CurEp,$b.CurEp)
        SharedQuestEligibility='UNVERIFIED: friendly QA duel has no mapped native quest condition'
    }
}
$path="$r/battle100-objectives-$Before-$After.json"
$record|ConvertTo-Json -Depth 8|Set-Content -Encoding UTF8 $path
$path
