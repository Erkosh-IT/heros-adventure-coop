param([ValidateSet('Join','Host')]$Role,[ValidatePattern('^\d{3}$')]$Tag)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Offline guest only'}
$reference="$PSScriptRoot/notes-reference101.png"
if(!(Test-Path $reference)){return}
if((Get-FileHash $reference).Hash -cne 'F73260784B19D1B50D3228144532DD1C1C88F9373CCE16375BEBB1E2C43E4C95'){throw 'Unknown notes reference'}
if(!('HeroDualUI' -as [type])){. "$PSScriptRoot/UI.ps1"}
$game=@(Get-Process Wulin | Where-Object Path -eq "C:\HeroDual\$Role\Wulin.exe")
if($game.Count -ne 1){throw 'Expected one scoped game window'}
$w=GameWindow $game[0]
if($w.W -ne 1518 -or $w.H -ne 814){return}
$ref=[Drawing.Bitmap]::new($reference)
try {
    for($attempt=0;$attempt -le 1;$attempt++){
        $frame=[Drawing.Bitmap]::new($w.W,$w.H)
        try {
            $graphics=[Drawing.Graphics]::FromImage($frame)
            try {$graphics.CopyFromScreen($w.X,$w.Y,0,0,$frame.Size)} finally {$graphics.Dispose()}
            $sum=0;$samples=0
            for($y=190;$y -le 240;$y+=3){
                for($x=490;$x -le 1220;$x+=5){
                    $a=$ref.GetPixel($x,$y);$b=$frame.GetPixel($x,$y)
                    $sum+=[math]::Abs([int]$a.R-$b.R)+[math]::Abs([int]$a.G-$b.G)+[math]::Abs([int]$a.B-$b.B)
                    $samples+=3
                }
            }
            $delta=$sum/$samples
            [pscustomobject]@{Role=$Role;Tag=$Tag;Pid=$game[0].Id;Mean=$delta;Attempt=$attempt} |
                ConvertTo-Json | Set-Content "C:\HeroResults\qa101-notes-$Tag-$Role-$attempt.json"
            if($delta -gt 4){return}
            if($attempt){throw 'Stock patch notes did not close'}
            $frame.Save("C:\HeroResults\qa101-notes-$Tag-$Role.png")
        } finally {$frame.Dispose()}
        ClickGame $game[0] 1200 212
        Start-Sleep -Milliseconds 900
    }
} finally {$ref.Dispose()}
