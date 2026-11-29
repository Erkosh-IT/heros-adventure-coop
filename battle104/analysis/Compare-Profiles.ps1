param([Parameter(Mandatory)][string]$Index,[Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference='Stop'
$i=Get-Content $Index -Raw -Encoding UTF8|ConvertFrom-Json
$b=Split-Path $Index
function Snapshot($sample){
    $p=$sample.Battle.DonorSkill
    if(!$p.NativeCharacter -or !$p.Skills -or $null -eq $sample.Battle.Bag){throw 'Absent personal profile or inventory'}
    $rows=@(foreach($skill in $p.Skills|Sort-Object Id){
        if($skill.Owner -ne $p.NativeCharacter){throw 'Skill belongs to another native profile'}
        [ordered]@{Id=$skill.Id;Rank=$skill.Level;Cost=$skill.EpCost}
    })
    [ordered]@{Instance=$p.InstanceId;Template=$p.TempleteUid;Level=$p.Level;HP=$p.CurHp;MaxHP=$p.MaxHP;
        EP=$p.CurEp;MaxEP=$p.MaxEP;Effective=$p.Effective;Skills=$rows;Equipment=$p.Gear;
        GearModifiers=$p.GearModifiers;Bag=$sample.Battle.Bag}
}
function FatigueEvidence($sample){
    $props=($sample.Battle.Personal|ConvertFrom-Json).Properties
    $rows=@(foreach($key in '防御','轻功'){
        $stat=$props.NativeSources.All.$key
        [ordered]@{Key=$key;Base=$stat.Base;Percent=$stat.Percent;Final=$stat.Final;Decimal=$stat.Decimal}
    })
    [ordered]@{Name=$props.External.NativeStaminaName;Modifiers=$props.External.Full;Stats=$rows}
}
function MatchesFatigueChange($prev,$now,$before,$after){
    if($prev.Effective.Count -ne 6 -or $now.Effective.Count -ne 6){return $false}
    foreach($idx in 0,1,2,5){if($prev.Effective[$idx] -ne $now.Effective[$idx]){return $false}}
    if($before.Name -notlike '*Exhausted*' -or $after.Name -notlike '*Extreme fatigue*'){return $false}
    for($i=0;$i -lt 2;$i++){
        $a=$before.Stats[$i];$z=$after.Stats[$i]
        if($a.Base -ne $z.Base -or $a.Percent -ne -0.2 -or $z.Percent -ne -0.3 -or
           $a.Percent -ne $before.Modifiers[$i+1] -or $z.Percent -ne $after.Modifiers[$i+1] -or
           $a.Decimal -ne ([decimal]$a.Base*(1+[decimal]$a.Percent)) -or
           $z.Decimal -ne ([decimal]$z.Base*(1+[decimal]$z.Percent)) -or
           $a.Final -ne $prev.Effective[$i+3] -or $z.Final -ne $now.Effective[$i+3]){return $false}
    }
    return $true
}
$reports=foreach($role in 'Host','Join'){
    $original=$null
    foreach($phase in 'Before','After','Saved','Post'){
        $sample=Get-Content "$b/npc99-$($i.$phase)-$role/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json
        $profile=Snapshot $sample
        $fatigue=FatigueEvidence $sample
        if(!$original){$original=$profile;$originalFatigue=$fatigue}
        $diff=@(foreach($field in $profile.Keys){
            if((ConvertTo-Json $original[$field] -Depth 8 -Compress) -cne
               (ConvertTo-Json $profile[$field] -Depth 8 -Compress)){$field}
        })
        $explained=$diff.Count -eq 1 -and $diff[0] -ceq 'Effective' -and (MatchesFatigueChange $original $profile $originalFatigue $fatigue)
        if($phase -ceq 'Saved'){$savedProfile=ConvertTo-Json $profile -Depth 8 -Compress}
        if($phase -ceq 'Post' -and $savedProfile -cne (ConvertTo-Json $profile -Depth 8 -Compress)){throw "$role saved profile differs on fresh reload"}
        [ordered]@{Role=$role;Phase=$phase;PID=$sample.PID;ChangedPersonalFields=$diff;VerifiedFatigueChange=$explained;Profile=$profile;NativeFatigue=$fatigue}
    }
}
$reports|ConvertTo-Json -Depth 10|Set-Content $OutputFile -Encoding UTF8
if(@($reports|Where-Object {$_.ChangedPersonalFields.Count -and !$_.VerifiedFatigueChange}).Count){throw "Unexplained personal field changes in $OutputFile"}
