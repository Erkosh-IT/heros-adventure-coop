param([Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or (Get-Content "$PSScriptRoot/pickup-target.txt" -Raw).Trim() -cne '1301,11,23204'){throw 'Disposable shrine test only'}
. "$PSScriptRoot/UI.ps1"
. "$PSScriptRoot/Character-Actions.ps1"
$d="C:\HeroDual\$Role"
$p=@(Get-Process Wulin|Where-Object Path -eq "$d\Wulin.exe")
if($p.Count -ne 1){throw 'Expected exactly one running game for this role'}
$p=$p[0];$id=$p.Id
$out="C:\HeroResults\native-save-$Role-$id"
$slot="C:\Users\Hero$Role\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0\SaveObjectMapManager.save"
function WaitMenu([string]$kind){
    $limit=(Get-Date).AddSeconds(12)
    $ref=[Drawing.Bitmap]::new("$PSScriptRoot/shrine-menu/$kind.png")
    $region=[Drawing.Rectangle]::new(14,4,20,17)
    $panel=$ref.Clone($region,$ref.PixelFormat)
    try{
        do{
            Start-Sleep -Milliseconds 500
            $im=GameFrame $p
            try{
                if($im.Width -ne 1518 -or $im.Height -ne 814){throw 'Wrong game dimensions'}
                $sample=[CharacterMenuImage]::Sample($im)
                try{
                    $current=$sample.Clone($region,$sample.PixelFormat)
                    try{
                        [long]$sum=0
                        for($y=0;$y -lt $panel.Height;$y++){for($x=0;$x -lt $panel.Width;$x++){
                            $a=$panel.GetPixel($x,$y);$b=$current.GetPixel($x,$y)
                            $sum+=[Math]::Abs([int]$a.R-$b.R)+[Math]::Abs([int]$a.G-$b.G)+[Math]::Abs([int]$a.B-$b.B)
                        }}
                        $distance=$sum/(3*$panel.Width*$panel.Height)
                    }finally{$current.Dispose()}
                }finally{$sample.Dispose()}
                if($distance -lt 6){$im.Save("$out-$kind.png");return}
            }finally{$im.Dispose()}
        }while((Get-Date) -lt $limit)
    }finally{$panel.Dispose();$ref.Dispose()}
    Picture $p "$out-unrecognized.png";throw "Could not verify the $kind menu"
}
try{
    $native=Get-Content "$d/BepInEx/LogOutput.log"|Where-Object {$_ -cmatch 'COLLECTIBLE QA state '}|Select-Object -Last 1
    if($native -notmatch "pid=$id frame=\d+ map=(1301|1400) .+ item=(23204|27103) count=\d+ story=False control=True building=(11|6) .+ exact=True picked=True"){throw 'Controllable collected shrine required'}
    $mapId=[int]$Matches[1];$buildingId=[int]$Matches[3]
    if(Test-Path "$out.json"){throw 'Save already recorded for this process'}
    $before=(Get-FileHash $slot).Hash
    $null=GameWindow $p;Start-Sleep -Milliseconds 900;KeyGame $p 27 400
    Start-Sleep -Milliseconds 1000;ClickGame $p 755 315
    WaitMenu write
    ClickGame $p 753 239;WaitMenu overwrite
    $now=[DateTime]::UtcNow;ClickGame $p 665 486
    $end=(Get-Date).AddSeconds(17)
    do{Start-Sleep -Milliseconds 400;$f=Get-Item -LiteralPath $slot;$after=(Get-FileHash $slot).Hash}while(($f.LastWriteTimeUtc -lt $now -or $after -ceq $before) -and (Get-Date) -lt $end)
    if($f.LastWriteTimeUtc -lt $now -or $after -ceq $before){throw 'Native slot did not change after the confirmed save'}
    Picture $p "$out-saved.png"
    [pscustomobject]@{Role=$Role;PID=$id;Map=$mapId;Building=$buildingId;BeforeMapSHA256=$before;AfterMapSHA256=$after;ModifiedUtc=$f.LastWriteTimeUtc.ToString('o')}|ConvertTo-Json|Set-Content "$out.json"
}catch{$_|Out-String|Set-Content "$out-error.txt";exit 1}
