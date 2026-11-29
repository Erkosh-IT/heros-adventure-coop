param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$mod=Split-Path $PSScriptRoot
$name='HerosAdventureCoop.Diagnostics.dll'
$base="$mod/build/playable-0.9.8-2ab25ead"
$prior=(Get-Content "$base/build.json" -Raw|ConvertFrom-Json).Sources
$current=Get-Content "$PSScriptRoot/bin/build.json" -Raw|ConvertFrom-Json
$shared=@($prior|Where-Object {$_.File -notin 'playable98/Build.ps1','playable98/StashPanel.cs','playable98/DiagnosticPlugin.cs'})
foreach($file in $shared){
    $row=@($current.Sources|Where-Object File -ceq $file.File)
    if($row.Count -ne 1 -or $row[0].SHA256 -cne $file.SHA256){throw "Shared source mismatch: $($file.File)"}
}
Add-Type -Path "$(Split-Path $mod)/test-install/BepInEx/core/Mono.Cecil.dll"
function Inspect($file){
    $module=[Mono.Cecil.ModuleDefinition]::ReadModule($file)
    try{
        $panel=$module.GetType('HerosAdventureCoop.StashPanel')
        $update=$panel.Methods|Where-Object Name -ceq Update
        $calls=@($update.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference]}|ForEach-Object {$_.Operand.DeclaringType.Name+'::'+$_.Operand.Name})
        $native=[Array]::IndexOf($calls,'NativeStashBag::Tick')
        $ledger=[Array]::IndexOf($calls,'RepeatStash::Tick')
        $options=[Array]::IndexOf($calls,'InteractiveUi::IsActive')
        $talk=[Array]::IndexOf($calls,'UiSingletonPrefab`1::IsShowing')
        $generic=@($update.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -ceq 'IsShowing' -and $_.Operand.DeclaringType.FullName -like '*<*NpcBigTalk>'})
        $click=[Array]::IndexOf($calls,'Input::GetMouseButtonDown')
        $hide=[Array]::IndexOf($calls,'GameObject::SetActive')
        $greeting=[Array]::IndexOf($calls,'StashPanel::NpcOwnsLocalControl')
        $lockCheck=$panel.Methods|Where-Object Name -ceq NpcOwnsLocalControl
        $getters=@($lockCheck.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference]}|ForEach-Object {$_.Operand.Name})
        $generic.Count -eq 1 -and $native -ge 0 -and $ledger -gt $native -and $options -gt $ledger -and $talk -gt $options -and $greeting -gt $talk -and $hide -gt $greeting -and $click -gt $hide -and 'get_CurrentInteractiveTarget' -in $getters -and 'get_PlayerIsControlable' -in $getters -and 'get_timeScale' -in $getters
    }finally{$module.Dispose()}
}
$candidate=Inspect "$PSScriptRoot/bin/$name"
$old=Inspect "$base/$name"
$exploratory=Inspect "$mod/build/npc-0.9.9-12feaa00/$name"
$greetingOnly=Inspect "$mod/build/npc-0.9.9-ae39705f/$name"
if(!$candidate -or $old -or $exploratory -or $greetingOnly){throw 'Compiled input guard or baseline negative control failed'}
@{Candidate=$current.SHA256;SharedInputs=$shared.Count;GuardCallOrder=$candidate;BaselineHasFullGuard=$old;OptionsOnlyHasFullGuard=$exploratory;GreetingOnlyHasFullGuard=$greetingOnly}|ConvertTo-Json|Set-Content "$OutputDirectory/npc-guard.json" -Encoding UTF8
