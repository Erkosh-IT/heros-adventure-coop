param([ValidateSet('Host','Join')][string]$Role='Join')
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke'){throw 'Disposable guest only'}
. "$PSScriptRoot/UI.ps1"
. "$PSScriptRoot/Character-Actions.ps1"
$d="C:\HeroDual\$Role";$p=@(Get-Process Wulin|Where-Object Path -ieq "$d\Wulin.exe")
if($p.Count -ne 1){throw 'One role process needed'};$p=$p[0]
$trace="C:\HeroResults\dialogue-$($p.Id)-$([datetime]::UtcNow.ToString('HHmmss')).txt"
for($i=0;$i -lt 60;$i++){
    $frame=GameFrame $p
    try{
        if($frame.Width -ne 1518 -or $frame.Height -ne 814){throw 'Unexpected dimensions'}
        $matching=0
        foreach($xy in @(@(450,640),@(1065,640),@(820,656))){
            $c=$frame.GetPixel($xy[0],$xy[1]);if($c.R -ge 200 -and $c.R -le 234 -and $c.G -ge 191 -and $c.G -le 221 -and $c.B -ge 164 -and $c.B -le 199){$matching++}
        }
        $hint=$frame.GetPixel(1348,70)
        if($matching -ne 3 -or $hint.R -lt 230 -or $hint.G -lt 230){
            $frame.Save($trace.Replace('.txt','-end.png'));break
        }
    }finally{$frame.Dispose()}
    "$([datetime]::UtcNow.ToString('o')) pid=$($p.Id) normal dialogue advance"|Add-Content $trace
    ClickGame $p 1074 651;Start-Sleep -Milliseconds 1200
}
