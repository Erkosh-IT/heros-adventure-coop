param([Parameter(Mandatory)][string]$Run,[ValidateSet('Host','Join')][string[]]$Roles=@('Host','Join'))
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$runPath=(Resolve-Path $Run).Path
if((Split-Path $runPath) -ne (Resolve-Path "$mod/build").Path -or (Split-Path $runPath -Leaf) -notmatch '^thelastgame-dual-[a-f0-9]{10}$'){throw 'Expected a protected local dual test'}
$pre=Get-Content "$runPath/pickup-dual-preflight.json" -Raw|ConvertFrom-Json
if(!$pre.SharedPickup -or $pre.SharedDoor -or $pre.ObservedMap -ne 1301 -or $pre.Building -ne 11 -or $pre.Item -ne 23204 -or $pre.UntouchedNativeCount -ne 0){throw 'Wrong fixture'}
. "$mod/character/qa/Character-Actions.ps1"
$reference="$mod/build/thelastgame-dual-62216cf9ff/results"
$samples=@{}
function Sample([string]$file){
    $im=[Drawing.Bitmap]::new($file)
    try{
        if($im.Width -ne 1518 -or $im.Height -ne 814){throw 'Expected reference resolution for scoped menu actions'}
        [CharacterMenuImage]::Sample($im)
    }finally{$im.Dispose()}
}
function Send([string[]]$lines){
    & "$PSScriptRoot/Send-Shrine.ps1" -Run $runPath -Actions $lines
}
try{
    $refs=@{bulletin="$reference/005-Host.png";title="$reference/014-Host.png";slot="$reference/006-Host.png";
        translation="$mod/build/thelastgame-dual-34a1465198/results/008-Host.png"}
    $click=@{bulletin='1200 210';translation='758 574';title='1017 514';slot='760 295'}
    foreach($name in $refs.Keys){$samples[$name]=Sample $refs[$name]}
    foreach($role in $Roles){
        for($step=0;$step -lt 9;$step++){
            $tag=Send @("$role shot","$role info")
            if(Select-String -Path "$runPath/results/$tag-$role-LogOutput.log" -Pattern 'SHRINE QA state .* map=1301 ' -Quiet){"$tag $role already loaded";break}
            $screen=Sample "$runPath/results/$tag-$role.png"
            try{
                $ranking=@(foreach($n in $refs.Keys){[pscustomobject]@{Name=$n;Score=[CharacterMenuImage]::Distance($screen,$samples[$n])}})
            }finally{$screen.Dispose()}
            $sorted=@($ranking|Sort-Object Score)
            if($sorted[0].Score -gt 10 -or $sorted[1].Score-$sorted[0].Score -lt 2){throw "$tag $role screen not recognized. Inspect PNG before further input."}
            $name=$sorted[0].Name
            $inputTag=Send @("$role click $($click[$name])","$role wait 1600")
            "$inputTag $role $name"
            if($name -eq 'slot'){break}
            if($step -eq 8){throw "$role manual slot not reached"}
        }
    }
}finally{foreach($sample in $samples.Values){$sample.Dispose()}}
