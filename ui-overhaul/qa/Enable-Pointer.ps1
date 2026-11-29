param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$c="$r/control"
if((Split-Path $r) -cne "$m\build" -or !(Test-Path "$c/ui-pins.json")){throw 'Expected UI lab'}
function Once($source,$type){
 $open="Add-Type @'";$close=[regex]::Match($source,"(?m)^'@\r?$")
 if([regex]::Matches($source,[regex]::Escape($open)).Count -ne 1 -or !$close.Success){throw 'Unexpected native pointer implementation'}
 $source=$source.Insert($close.Index+$close.Length,[Environment]::NewLine+'}')
 $source.Replace($open,"if(!('$type' -as [type])){"+[Environment]::NewLine+$open)
}
$ui=[IO.File]::ReadAllText("$c/UI.ps1")
[IO.File]::WriteAllText("$c/UI.Pointer.ps1",(Once $ui 'HeroDualUI'),[Text.UTF8Encoding]::new($true))
$source=[IO.File]::ReadAllText("$c/Press-Game.ps1")
if(!$source.Contains('UI.Pointer.ps1')){
 $source=(Once $source 'CharacterClick').Replace('UI.ps1','UI.Pointer.ps1')
 [IO.File]::WriteAllText("$c/Press-Game.ps1",$source,[Text.UTF8Encoding]::new($true))
}
