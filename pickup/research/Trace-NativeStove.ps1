$ErrorActionPreference='Stop'
$project=(Resolve-Path "$PSScriptRoot/../../..").Path
$env:DOTNET_CLI_HOME="$project/offline-inspector/.dotnet-home"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$reader="$PSScriptRoot/native-reader/bin/Debug/net10.0/Read.dll"
& dotnet build "$PSScriptRoot/native-reader/Read.csproj" --configfile "$project/analysis-tools/endpoint/NuGet.Config" -v quiet
if($LASTEXITCODE){throw 'Static-reader build failed'}
function Decode([string]$File,[string[]]$Methods){
    $output=& dotnet $reader $project @Methods
    if($LASTEXITCODE){throw "Static reader failed on $File"}
    $output | Set-Content -LiteralPath "$PSScriptRoot/$File" -Encoding UTF8
}
Decode 'native-stove-first.txt' @('99B5DE:26E','xref:D16F10','MapManager::PickHiddenItem(','InteractiveObject::OnPickHiddenItem(','MapManager::IsPicked(')
Decode 'native-inventory.txt' @('PlayerTeamManager::PickupPack(','GameItemPack::.ctor(System.Collections.Generic.List`1<WuLin.InteractiveObject+ItemBoxData>)','GameItemPack::GetItemCountById(','GameItemPack::AddItem(System.Int32, System.Int32, System.Boolean)','InteractiveObject::get_HaveHiddenItems()')
Decode 'native-presentation.txt' @('xref:8E96B0','xref:BC5F80','xref:99B330','xref:99A2E0','xref:523740','InteractiveObject::UpdateSprite(System.Boolean)','InteractiveObject::UpdateCollider(','InteractiveObject::init()','InteractiveObject::get_HaveHiddenItems()')
Decode 'native-guards-and-restore.txt' @('436690:7D','62A286:3F','InteractiveObjectStateMachineData::Init(WuLin.InteractiveObject)','RoamingManager::PlayerInteractiveWithSceneObject()','GameItemPack::MergeInto(')
Decode 'native-context.txt' @('99B330:251','StateMachineDataContainer::SetData(','StateMachineDataContainer::GetData','StateMachineInstance::SetData(','InteractiveObjectStateMachineData::.ctor()')

Add-Type -Path "$project/test-install/BepInEx/core/Mono.Cecil.dll"
$rows=foreach($name in 'Assembly-CSharp','ModShare.Runtime'){
    $doc=[Mono.Cecil.AssemblyDefinition]::ReadAssembly("$project/offline-inspector/output/$name.dll")
    foreach($t in $doc.MainModule.Types){
        $include=$t.Name -in 'PlayerTeamManager','SaveObjectPlayerTeam','MapManager','SaveObjectMapManager','InteractiveObject','GameItemInstance','ItemRarityData','StateMachineDataContainer','InteractiveObjectStateMachineData','StartInteractiveWithObject'
        if($include){
            $types=@($t)+@($t.NestedTypes|Where-Object Name -in 'BuildingData','MapData','ItemBoxData')
            foreach($one in $types){
                foreach($f in $one.Fields){
                    $offset=$f.CustomAttributes.Where({$_.AttributeType.Name -eq 'FieldOffsetAttribute'})
                    if($offset){"$($f.FullName) @ $($offset.Fields.Argument.Value)"}
                }
            }
        }
        if($t.Name -eq 'GameEventType'){$t.Fields|Where-Object Constant -in 1900,401|ForEach-Object {"$($_.FullName) = $($_.Constant)"}}
        if($t.Name -eq 'PlayerTeamManager'){
            $t.Methods.Where({$_.Name -eq 'PickupPack'})[0].Parameters | ForEach-Object {"PickupPack arg$($_.Index) $($_.ParameterType.FullName) $($_.Name)"}
        }
    }
    $doc.Dispose()
}
$rows|Set-Content "$PSScriptRoot/native-fields.txt" -Encoding UTF8