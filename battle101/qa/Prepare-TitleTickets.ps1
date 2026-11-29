param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$c="$r/control"
[xml]$isolation=Get-Content "$r/Dual.wsb" -Raw
if($isolation.Configuration.Networking -cne 'Disable' -or $isolation.Configuration.ClipboardRedirection -cne 'Disable' -or (Test-Path "$r/results/done.txt")){throw 'Active offline guest required'}
$helper=@'
param([ValidateSet('Host','Join')][string]$Role)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke'){throw 'Disposable guest only'}
$p=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ceq "C:\HeroDual\$Role\Wulin.exe")
if($p.Count -ne 1){return}
$pid0=$p[0].Id;$born=$p[0].StartTime.ToUniversalTime();$root="C:\Users\Hero$Role\AppData\Local\HeroCoopQA98"
foreach($suffix in '.request.consumed','.request'){
 $ticket=Join-Path $root "qa-load-$pid0$suffix"
 if(!(Test-Path -LiteralPath $ticket)){continue}
 $existing=Get-Item -LiteralPath $ticket
 if($existing.PSIsContainer -or $existing.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected QA title marker'}
 if($existing.LastWriteTimeUtc -lt $born){
   $archived="$ticket.prior-$($existing.LastWriteTimeUtc.Ticks)-$($born.Ticks)"
   [IO.File]::Move($ticket,$archived)
   @{Role=$Role;PID=$pid0;Marker=$existing.Name;OlderThanProcess=$true;Birth=$born.ToString('o');OldWrite=$existing.LastWriteTimeUtc.ToString('o')}|ConvertTo-Json|Set-Content "C:\HeroResults\qa101-old-title-$Role-$pid0-$($born.Ticks)-$($existing.Name).json"
 }
}
'@
[IO.File]::WriteAllText("$c/Guest-TitleTicket101.ps1",$helper,[Text.UTF8Encoding]::new($true))
$reference=(Join-Path (Resolve-Path "$PSScriptRoot/../..") 'build/thelastgame-dual-799fb9d257/results/npc99-168-Host/screen.png')
if(Test-Path $reference){
 if((Get-FileHash $reference).Hash -cne 'F73260784B19D1B50D3228144532DD1C1C88F9373CCE16375BEBB1E2C43E4C95'){throw 'Unexpected reference frame'}
 Copy-Item $reference "$c/notes-reference101.png"
 Copy-Item "$PSScriptRoot/Dismiss-KnownNotes.ps1" $c -Force
 $path="$c/Guest-Map98.ps1";$src=[IO.File]::ReadAllText($path)
 if(!$src.Contains('Dismiss-KnownNotes.ps1')){
  $anchor=' & "$PSScriptRoot/Loot-Guest.ps1" -Role Join -Tag $Tag -Mode click'
  if([regex]::Matches($src,[regex]::Escape($anchor)).Count -ne 1){throw 'Expected known native search action'}
  $call=' & "$PSScriptRoot/Dismiss-KnownNotes.ps1" -Role Join -Tag $Tag'
  [IO.File]::WriteAllText($path,$src.Replace($anchor,$call+[Environment]::NewLine+$anchor),[Text.UTF8Encoding]::new($true))
 }
}
foreach($name in 'Guest-Action98.ps1','Guest-Npc99.ps1'){
 $path="$c/$name";$src=[IO.File]::ReadAllText($path)
 if($src.Contains('Guest-TitleTicket101.ps1')){continue}
 $anchor=if($name -ceq 'Guest-Action98.ps1'){"    if(`$a -eq 'parallel'){"}else{"  if(`$Action -ceq 'loadj'){"}
 if([regex]::Matches($src,[regex]::Escape($anchor)).Count -ne 1){throw "Expected known $name marker"}
 $call=if($name -ceq 'Guest-Action98.ps1'){'    if($a -ceq ''load''){& "$PSScriptRoot/Guest-TitleTicket101.ps1" -Role $Role}'}else{'  if($Action -ceq ''loadj'' -or $Action -like ''load_*''){& "$PSScriptRoot/Guest-TitleTicket101.ps1" -Role $Role}'}
 [IO.File]::WriteAllText($path,$src.Replace($anchor,$call+[Environment]::NewLine+$anchor),[Text.UTF8Encoding]::new($true))
}
