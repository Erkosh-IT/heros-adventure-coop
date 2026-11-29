$ErrorActionPreference='Stop'
$project=(Resolve-Path "$PSScriptRoot/../../..").Path
$file="$project/offline-inspector/output/Assembly-CSharp.dll"
$cecil="$project/test-install/BepInEx/core/Mono.Cecil.dll"
$pins=Get-Content "$project/mod/replay97/interop-inputs.sha256"
foreach($p in $file,$cecil){
    $rel=$p.Substring($project.Length+1).Replace('\','/')
    if("$rel $((Get-FileHash $p).Hash)" -notin $pins){throw "Unrecognized metadata input $rel"}
}
Add-Type -Path $cecil
$module=[Mono.Cecil.ModuleDefinition]::ReadModule($file)
try{
    $groups=[ordered]@{
        'WuLin.StoryManager'=@('FindTalkToNpcCondition','CheckConditonTalkNpc','IsChoiceTurnOff','GetGraphData','IsTimeOut','IsFailed','IsComplated','StoryComplated','OnCommonBattleEnd','StartBattleEvent')
        'WuLin.BattleManager'=@('get_battleFinishResult','BattleComplete')
    }
    $rows=foreach($name in $groups.Keys){
        $type=$module.GetType($name)
        foreach($method in $groups[$name]){
            $matches=@($type.Methods|Where-Object Name -ceq $method)
            if(!$matches.Count){throw "Missing $name.$method"}
            foreach($m in $matches){
                $address=$m.CustomAttributes|Where-Object {$_.AttributeType.Name -ceq 'AddressAttribute'}
                $rva=($address.Fields|Where-Object Name -ceq 'RVA').Argument.Value
                [pscustomobject]@{Signature=$m.FullName;RVA=$rva}
            }
        }
    }
    $facts=[ordered]@{Metadata=(Get-FileHash $file).Hash;Methods=@($rows);GraphFields=@($module.GetType('WuLin.SaveObjectStory/GraphData').Fields.FullName);FinishConditionFields=@($module.GetType('WuLin.BattleFinishCondition').Fields.FullName)}
    $facts|ConvertTo-Json -Depth 4|Set-Content "$PSScriptRoot/progression-metadata.json" -Encoding UTF8
}finally{$module.Dispose()}
