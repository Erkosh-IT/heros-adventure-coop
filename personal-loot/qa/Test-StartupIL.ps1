$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$archive="$mod/build/personal-loot-0.9.3-d26f4d9b"
$dll="$archive/HerosAdventureCoop.Diagnostics.dll"
$pin='D26F4D9B0A098BA1BF9164A8F01FA1F3114B82D8B465CB4F7D79769018976D4E'
if((Get-FileHash $dll).Hash -cne $pin){throw 'Unexpected personal-loot DLL'}
$null=[Reflection.Assembly]::LoadFrom((Resolve-Path "$mod/../analysis-tools/disassemble/bin/Debug/net10.0/Mono.Cecil.dll").Path)
$assembly=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($dll)
try{
    $load=($assembly.MainModule.Types|Where-Object Name -ceq DiagnosticPlugin).Methods|Where-Object Name -ceq Load
    $il=$load.Body.Instructions
    $names=@('coop-pickup','coop-collectibles','coop-pickup-v2','coop-recovery','coop-checkpoints')
    $literals=@($il|Where-Object {$_.OpCode.Name -ceq 'ldstr'}|ForEach-Object Operand)
    foreach($name in $names){if($name -cnotin $literals){throw "Missing legacy directory check: $name"}}
    $types=@($assembly.MainModule.GetTypes()|ForEach-Object FullName)
    if($types -match '(SharedPickup|ShrineNative|PickupJournal|PickupChannel|PickupRouter|NativeCheckpoints|CheckpointRestore)' -or
        $literals -ccontains 'SharedPickup'){throw 'Exclusive adapter or config binding present'}
    $guard=$il|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -like '*Directory::Exists(*)'}
    $enumerate=$guard.Next.Next.Next
    $any=$enumerate.Next
    $missing=$guard.Next.Operand
    $store=$any.Next.Operand
    $check=$store.Next.Next
    $skip=$check.Operand
    if($guard.Next.OpCode.Name -ne 'brfalse.s' -or $missing.OpCode.Name -ne 'ldc.i4.0' -or
        $enumerate.Operand.Name -cne 'EnumerateFileSystemEntries' -or $any.Operand.Name -cne 'Any' -or
        $missing.Next.Offset -ne $store.Offset -or $store.Operand.Index -ne $store.Next.Operand.Index -or
        $check.OpCode.Name -cne 'brfalse.s'){throw 'Directory predicate control flow differs'}
    $match=@($il|Where-Object {$_.Offset -gt $check.Offset -and $_.Offset -lt $skip.Offset})
    if($match[-1].OpCode.Name -ne 'leave' -or $match[-1].Operand.OpCode.Name -ne 'ret' -or
       !($match|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -ceq 'LogError'})){
        throw 'Matching directory does not end startup with an error'
    }
    $back=$il|Where-Object {$_.Offset -gt $skip.Offset -and $_.OpCode.Name -eq 'blt' -and $_.Operand.Offset -lt $guard.Offset}
    $link=@($il|Where-Object {$_.OpCode.Name -eq 'newobj' -and $_.Operand.DeclaringType.Name -ceq 'DiamondLink'})
    if(!$back -or $link.Count -ne 1 -or $back.Offset -ge $link[0].Offset){throw 'Expected legacy checks before link construction'}
    foreach($ref in $assembly.MainModule.GetMemberReferences()){
        if($ref.Name -cin 'PickupPack','PickHiddenItem' -or $ref.DeclaringType.Name -cin 'StartInteractiveWithObject','StartInteractiveWithObjectActionNode'){
            throw "Unexpected native loot reference: $ref"
        }
    }
    "PASS pinned personal DLL $pin"
    "PASS five legacy directory names, Exists + EnumerateFileSystemEntries + Any, refusal returns before DiamondLink construction"
    "PASS no SharedPickup binding, exclusive adapters, native item grants, building marks or OpenChest node references"
    "Scope: compiled managed IL inspection. Native game and plugin initialization were not executed by this verifier."
}finally{$assembly.Dispose()}
