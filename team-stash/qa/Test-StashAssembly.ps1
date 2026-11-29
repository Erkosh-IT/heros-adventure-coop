param([Parameter(Mandatory)][string]$Release)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$dir=(Resolve-Path $Release).Path
$manifest=Get-Content "$dir/build.json" -Raw|ConvertFrom-Json
$dll="$dir/HerosAdventureCoop.Diagnostics.dll"
if((Get-FileHash $dll).Hash -cne $manifest.SHA256){throw 'Candidate fingerprint mismatch'}
$cecil=Resolve-Path "$mod/../analysis-tools/disassemble/bin/Debug/net10.0/Mono.Cecil.dll"
$null=[Reflection.Assembly]::LoadFrom($cecil.Path)
$assembly=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($dll)
try{
    if($assembly.Name.Version -ne [version]'0.9.4.0'){throw 'Unexpected assembly version'}
    $types=@($assembly.MainModule.GetTypes())
    $ledger=@($types|Where-Object Name -ceq StashLedger)
    if($ledger.Count -ne 1 -or 'CommitSynthetic' -cin $ledger[0].Methods.Name){throw 'Unexpected production ledger surface'}
    $refs=$assembly.MainModule.GetMemberReferences()
    foreach($ref in $refs){
        if($ref.DeclaringType.Name -cin 'GameItemPack','PlayerTeamManager','GameItemInstance','SaveObjectGame' -or
            $ref.Name -cin 'PickHiddenItem','PickupPack','AddItem','RemoveItem','TakeItem'){
            throw "Unexpected native inventory reference: $ref"
        }
    }
    if($types.FullName -match 'SharedPickup|PickupChannel|PickupJournal|ShrineNative|NativeCheckpoints'){
        throw 'Found retired pickup adapter'
    }
    $baseline=Get-Content "$mod/build/personal-loot-0.9.3-d26f4d9b/build.json" -Raw|ConvertFrom-Json
    $retained=@($baseline.Sources|Where-Object {$_.File -like 'net/*' -or $_.File -like 'character/*' -or $_.File -like 'src/*'})
    if($retained.Count -lt 8){throw 'Missing expected baseline sources'}
    foreach($file in $retained){
        $entry=@($manifest.Sources|Where-Object File -ceq $file.File)
        if($entry.Count -ne 1 -or $entry[0].SHA256 -cne $file.SHA256){throw "Changed baseline input: $($file.File)"}
    }
    "PASS pinned candidate $($manifest.SHA256)"
    'PASS production assembly excludes synthetic commit and exclusive pickup adapter'
    'PASS production assembly contains no references to examined native inventory write APIs'
    "PASS $($retained.Count) baseline character, frame, transport and observation inputs matched"
}finally{$assembly.Dispose()}
