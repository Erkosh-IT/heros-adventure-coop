param([ValidateSet('Host','Join','Both')][string]$Role='Both')
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\HeroSmoke' -or
    !(Test-Path 'C:\HeroSmoke\pickup-target.txt') -or (Get-Content 'C:\HeroSmoke\pickup-target.txt' -Raw).Trim() -cne '1301,11,23204'){throw 'Isolated pickup test only'}
. "$PSScriptRoot/UI.ps1"
. "$PSScriptRoot/Character-Actions.ps1"
$ref=@{};$roles=if($Role -eq 'Both'){@('Host','Join')}else{@($Role)}
$point=@{bulletin=@(1200,210);translation=@(758,574);title=@(1017,514);slot=@(760,295)}
$out='C:\HeroResults';$chron=[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfff');$trace="$out/menu-$chron.txt"
try{
    foreach($kind in $point.Keys){$ref[$kind]=[Drawing.Bitmap]::new("$PSScriptRoot/shrine-menu/$kind.png")}
    foreach($r in $roles){
        $game="C:\HeroDual\$r";$deadline=(Get-Date).AddMinutes(4);$step=0;$sent=$false;$unknown=0
        while((Get-Date) -lt $deadline){
            $procs=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -eq "$game\Wulin.exe")
            if($procs.Count -ne 1 -or !$procs[0].MainWindowHandle){Start-Sleep -Seconds 1;continue}
            $p=$procs[0];$pidActual=$p.Id
            $loaded=Select-String -LiteralPath "$game/BepInEx/LogOutput.log" -Pattern "SHRINE QA state .* pid=$pidActual frame=\d+ map=1301 .* count=\d+ story=False control=True building=11 .* exact=True picked=" -Quiet -ErrorAction SilentlyContinue
            if($loaded){"$r $pidActual already in controllable shrine"|Add-Content $trace;break}
            if($sent){Start-Sleep -Seconds 1;continue}
            try{$frame=GameFrame $p}catch{Start-Sleep -Seconds 1;continue}
            try{
                if($frame.Width -ne 1518 -or $frame.Height -ne 814){Start-Sleep -Seconds 1;continue}
                $small=[CharacterMenuImage]::Sample($frame)
                try{$ranking=@(foreach($kind in $point.Keys){[pscustomobject]@{Name=$kind;D=[CharacterMenuImage]::Distance($small,$ref[$kind])}})|Sort-Object D}finally{$small.Dispose()}
                if($ranking[0].D -gt 10 -or $ranking[1].D-$ranking[0].D -lt 2){
                    if((++$unknown) -eq 15){$frame.Save("$out/menu-$chron-$r-unknown.png");throw "Unrecognized $r screen. Inspect screenshot."}
                    Start-Sleep -Seconds 1;continue
                }
                $kind=$ranking[0].Name;$step++;$unknown=0
                if($step -gt 8){throw "Repeated $r menu input without entering shrine"}
                $frame.Save("$out/menu-$chron-$r-$step-$kind.png")
                $xy=$point[$kind];"$([datetime]::UtcNow.ToString('o')) $r pid=$pidActual screen=$kind click=$($xy -join ',')"|Add-Content $trace
                ClickGame $p $xy[0] $xy[1]
                if($kind -eq 'slot'){$sent=$true;break}
                Start-Sleep -Milliseconds 1250
            }finally{$frame.Dispose()}
        }
        if((Get-Date) -ge $deadline){throw "Timed out waiting for $r menu"}
    }
    'menu inputs complete'|Add-Content $trace
}catch{$_|Out-String|Add-Content $trace;exit 1}finally{foreach($image in $ref.Values){$image.Dispose()}}
