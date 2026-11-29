[CmdletBinding(DefaultParameterSetName='Run')]
param(
    [Parameter(Mandatory,ParameterSetName='Run')][string]$Run,
    [Parameter(Mandatory,ParameterSetName='Offline')][switch]$CheckReferences
)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
. "$mod/character/qa/Character-Actions.ps1"
$build=(Resolve-Path "$mod/build").Path
$scout="$build/thelastgame-dual-34a1465198/results"
$opening="$build/thelastgame-dual-71073774c1/results"
$references=[ordered]@{
    bulletin="$scout/007-Host.png"
    translation="$scout/008-Host.png"
    title="$opening/007-Host.png"
    slot="$opening/008-Host.png"
}
$click=@{bulletin='1200 210';translation='758 574';title='1017 514';slot='760 295'}
function Get-Sample([string]$path){
    $frame=[Drawing.Bitmap]::new($path)
    try{
        if($frame.Width -ne 1518 -or $frame.Height -ne 814){throw "Unexpected window size $($frame.Size)"}
        [CharacterMenuImage]::Sample($frame)
    }finally{$frame.Dispose()}
}
$samples=@{}
function Get-CheckpointMenu([string]$path){
    $sample=Get-Sample $path
    try{
        $distances=@(foreach($name in $references.Keys){
            [pscustomobject]@{Name=$name;Difference=[CharacterMenuImage]::Distance($samples[$name],$sample)}
        })
        $rank=@($distances|Sort-Object Difference)
        if($rank[0].Difference -le 10 -and $rank[1].Difference-$rank[0].Difference -ge 2){return $rank[0].Name}
        'unknown'
    }finally{$sample.Dispose()}
}
function Submit-MenuAction([string[]]$lines){
    $previous=Get-ChildItem -LiteralPath "$dir/commands" -File | Where-Object Name -match '^\d{3}\.txt$' | Sort-Object Name | Select-Object -Last 1
    $number=if($previous){1+[int]$previous.BaseName}else{1}
    if($number -gt 999 -or (Test-Path "$dir/results/done.txt")){throw 'Guest is closed or command range exhausted'}
    $id='{0:D3}' -f $number
    $bytes=[Text.Encoding]::ASCII.GetBytes(($lines -join [Environment]::NewLine)+[Environment]::NewLine)
    # Newly created numbered files avoid mapped-directory rename sharing violations.
    $handle=[IO.File]::Open("$dir/commands/$id.txt",[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{$handle.Write($bytes,0,$bytes.Length)}finally{$handle.Dispose()}
    $status="$dir/results/$id.status"
    $deadline=(Get-Date).AddSeconds(70)
    while((!(Test-Path -LiteralPath $status) -or (Get-Item -LiteralPath $status).Length -lt 2) -and (Get-Date) -lt $deadline){Start-Sleep -Milliseconds 250}
    if(!(Test-Path -LiteralPath $status)){throw "Pending command $id"}
    $receipt=(Get-Content -LiteralPath $status -Raw).Trim()
    if($receipt -cne 'OK'){throw "$id $receipt"}
    $id
}
try{
    foreach($name in $references.Keys){$samples[$name]=Get-Sample $references[$name]}
    if($CheckReferences){
        foreach($name in $references.Keys){if((Get-CheckpointMenu $references[$name]) -cne $name){throw "Reference collision for $name"}}
        foreach($negative in "$scout/009-Host.png","$scout/010-Host.png","$scout/011-Host.png","$opening/011-Host.png"){
            if((Get-CheckpointMenu $negative) -cne 'unknown'){throw "Non-menu screenshot accepted: $negative"}
        }
        'PASS four menu references, rejected loading, two distinct roaming scenes and world map'
        return
    }
    $dir=(Resolve-Path -LiteralPath $Run).Path
    if((Split-Path $dir) -ne $build -or (Split-Path $dir -Leaf) -notmatch '^thelastgame-dual-[a-f0-9]{10}$'){throw 'Expected isolated test directory'}
    $preflight=Get-Content "$dir/interaction-preflight.json" -Raw|ConvertFrom-Json
    $forest=(Resolve-Path "$build/thelastgame-dual-b3bb6f185a/results/qa-saves-forest").Path
    if($preflight.Version -ne '0.9.0.0' -or $preflight.Checkpoint -ne $forest -or
       $preflight.CheckpointManifestSHA256 -ne (Get-FileHash "$forest/manifest.json").Hash){throw 'Expected 0.9.0 forest fixture'}
    $requested=@{}
    foreach($role in 'Host','Join'){
        for($step=0;$step -lt 7;$step++){
            $id=Submit-MenuAction @("$role shot","$role info")
            $loaded=Select-String -Path "$dir/results/$id-$role-LogOutput.log" -Pattern 'VISUAL LOAD requested=([1-9][0-9]*)' | Select-Object -Last 1
            if($loaded){
                if($loaded.Matches[0].Groups[1].Value -ne '1400'){throw "$role is already on a different map. See $id-$role.png."}
                $requested[$role]=$true
                "$id $role forest load already requested"
                break
            }
            $state=Get-CheckpointMenu "$dir/results/$id-$role.png"
            if($state -eq 'unknown'){throw "$role unrecognized foreground game screen. See $id-$role.png."}
            $action=Submit-MenuAction @("$role click $($click[$state])","$role wait 1600")
            "$action $role $state"
            if($state -eq 'slot'){$requested[$role]=$true;break}
        }
        if(!$requested[$role]){throw "$role did not reach the manual slot"}
    }
    'Both manual-slot loads requested. Verify map 1400, native grid positions and reciprocal peer telemetry separately.'
}finally{foreach($sample in $samples.Values){$sample.Dispose()}}
