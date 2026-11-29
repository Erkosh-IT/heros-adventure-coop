param([string[]]$Type,[string]$Member='.',[switch]$NamesOnly)
$ErrorActionPreference='Stop'
$project=(Resolve-Path "$PSScriptRoot/../../..").Path
Add-Type -Path "$project/test-install/BepInEx/core/Mono.Cecil.dll"
$a=[Mono.Cecil.AssemblyDefinition]::ReadAssembly("$project/offline-inspector/interop/Assembly-CSharp.dll")
try{
 foreach($t in $a.MainModule.Types){
    if(!($Type|Where-Object {$t.FullName -like $_})){continue}
    if($NamesOnly){$t.FullName;continue}
    "$($t.FullName) : $($t.BaseType)"
    foreach($m in $t.Methods){if($m.Name -match $Member -and $m.Name -notmatch '^set_|^\.ctor|^\.cctor'){ $m.FullName }}
 }
}finally{$a.Dispose()}
