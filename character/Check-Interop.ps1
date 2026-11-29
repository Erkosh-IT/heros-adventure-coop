param([string]$Plugin=(Join-Path $PSScriptRoot 'bin/HerosAdventureCoop.Diagnostics.dll'))
$ErrorActionPreference='Stop'
$project=Split-Path (Split-Path $PSScriptRoot)
Add-Type -Path "$project/test-install/BepInEx/core/Mono.Cecil.dll"
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
foreach($p in 'offline-inspector/interop','test-install/dotnet','test-install/BepInEx/core'){$resolver.AddSearchDirectory((Join-Path $project $p))}
$options=[Mono.Cecil.ReaderParameters]::new();$options.AssemblyResolver=$resolver
$assembly=[Mono.Cecil.AssemblyDefinition]::ReadAssembly((Resolve-Path $Plugin).Path,$options)
$checked=@{}
function CheckMethod($method){
    if(!$method.HasBody){return}
    foreach($operation in $method.Body.Instructions){
        if($operation.Operand -is [string] -and $operation.Operand -eq 'Method unstripping failed'){throw "Unstripped stub: $($method.FullName)"}
        $ref=$operation.Operand
        if($ref -isnot [Mono.Cecil.MethodReference] -or $ref.DeclaringType.Namespace -notlike 'UnityEngine*'){continue}
        if($ref.DeclaringType -is [Mono.Cecil.ArrayType]){continue} # CLR rectangular array intrinsics
        $resolved=$ref.Resolve()
        if(!$resolved){throw "Missing method $ref"}
        if($checked.ContainsKey($resolved.FullName)){continue}
        $checked[$resolved.FullName]=$true
        CheckMethod $resolved
    }
}
try{
    $type=$assembly.MainModule.GetType('HerosAdventureCoop.NativeRemote')
    if(!$type){throw 'Missing native sprite renderer'}
    foreach($method in $type.Methods){CheckMethod $method}
    if(!$checked.Count){throw 'No renderer wrappers checked'}
    $calls=@($type.Methods.Body.Instructions.Operand|Where-Object {$_ -is [Mono.Cecil.MethodReference]})
    $game=@($calls|Where-Object {$_.DeclaringType.Scope.Name -eq 'Assembly-CSharp'}|ForEach-Object FullName|Sort-Object -Unique)
    $expected=@('UnityEngine.Animator WuLin.Role::get_Ani()','UnityEngine.SpriteRenderer WuLin.Role::get_m_sprite()','UnityEngine.Vector3Int Player::get_Pos()')
    if(Compare-Object $expected $game){throw "Review the native renderer's game calls: $game"}
    $components=@($calls|Where-Object Name -eq 'AddComponent'|ForEach-Object {$_.GenericArguments.FullName}|Sort-Object -Unique)
    if((Compare-Object @('UnityEngine.Rendering.SortingGroup','UnityEngine.SpriteRenderer') $components) -or ($calls.Name -contains 'Instantiate')){
        throw 'Review the remote object components or clone calls'
    }
    "PASS the remote character helper only reads the native Animator, SpriteRenderer and diagnostic position; added components: $($components -join ', ')."
    "PASS resolved $($checked.Count) Unity methods reachable from the remote character helper without finding an unstripping stub."
}finally{$assembly.Dispose();$resolver.Dispose()}
