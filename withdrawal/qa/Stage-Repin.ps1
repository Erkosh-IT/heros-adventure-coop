param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Release)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$c="$r/control"
$rel=(Resolve-Path $Release).Path
$lab=Get-Content "$c/recovery-lab.json" -Raw|ConvertFrom-Json
$old=$lab.Candidate
$new=(Get-Content "$rel/build.json" -Raw|ConvertFrom-Json).SHA256
$dll='HerosAdventureCoop.Diagnostics.dll'
$wsb=[xml][IO.File]::ReadAllText("$r/Dual.wsb")
if($lab.Scope -cne 'TheLastGame GSE 0.9.6 disposable withdrawal' -or $wsb.Configuration.Networking -cne 'Disable' -or
   $wsb.Configuration.ClipboardRedirection -cne 'Disable' -or (Get-FileHash "$r/Dual.wsb").Hash -cne $lab.WSBSHA256 -or
   (Get-FileHash "$c/upgrade/$dll").Hash -cne $old -or $old -ceq $new -or (Get-FileHash "$rel/$dll").Hash -cne $new){throw 'Unexpected isolated release change'}
$previous="$r/repin-before-$($new.Substring(0,8))"
if(Test-Path $previous){throw 'Backup already exists'}
[void][IO.Directory]::CreateDirectory($previous)
Copy-Item "$c/upgrade/$dll" $previous
foreach($f in 'Recovery-Guest.ps1','character-release.json','ForestExit-Guest.ps1','recovery-lab.json','withdrawal-case-candidate.txt'){
 Copy-Item "$c/$f" $previous
}
[void][IO.Directory]::CreateDirectory("$previous/verifiers")
Get-ChildItem "$r/verifiers" -File -Filter '*.ps1'|ForEach-Object{Copy-Item $_.FullName "$previous/verifiers"}
Copy-Item "$PSScriptRoot/Repin-WithdrawalGuest.ps1" "$c/Repin-WithdrawalGuest.ps1" -Force
Copy-Item "$PSScriptRoot/cases/Case-Guest.ps1" "$c/Case-Guest.ps1" -Force
Copy-Item "$rel/$dll" "$c/upgrade/$dll" -Force
foreach($path in @("$c/character-release.json","$c/ForestExit-Guest.ps1","$c/withdrawal-case-candidate.txt") + @(Get-ChildItem "$r/verifiers" -File -Filter '*.ps1'|ForEach-Object FullName)){
 $text=[IO.File]::ReadAllText($path)
 if($text.Contains($old)){[IO.File]::WriteAllText($path,$text.Replace($old,$new),[Text.UTF8Encoding]::new($true))}
}
$g="$c/Recovery-Guest.ps1"
$text=[IO.File]::ReadAllText($g)
if(!$text.Contains("'repin96'")){
 $needle="    if(`$operation -ceq 'upgrade96')"
 if(!$text.Contains($needle)){throw 'Unknown guest controller'}
 $replacement="    if(`$operation -ceq 'repin96'){& `"`$PSScriptRoot/Repin-WithdrawalGuest.ps1`" -Tag `$Tag;return}"
 [IO.File]::WriteAllText($g,$text.Replace($needle,$replacement+[Environment]::NewLine+$needle),[Text.UTF8Encoding]::new($true))
}
$campaign=([guid](Get-Content "$c/campaign.txt" -Raw)).ToString('N')
@{From=$old;To=$new;Campaign=$campaign}|ConvertTo-Json|Set-Content "$c/withdrawal-repin-spec.json"
$lab.Candidate=$new
$lab|ConvertTo-Json|Set-Content "$c/recovery-lab.json" -Encoding UTF8
