param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$r=(Resolve-Path $Run).Path
$c="$r/control"
$from='1819DBDF5BA8736B9F498F723E3E12A6BCF00239A0D396A7E2862CF13C0BF15A'
$lab=Get-Content "$c/recovery-lab.json" -Raw|ConvertFrom-Json
if((Split-Path $r) -cne "$mod\build" -or $lab.Candidate -cne $from -or (Get-FileHash "$r/Dual.wsb").Hash -cne $lab.WSBSHA256){throw 'Unexpected funding lab'}
$dir=[IO.Directory]::CreateDirectory("$r/qa97-backup").FullName
foreach($change in (Get-Content "$mod/withdrawal/qa/title/controller-updates.json" -Raw|ConvertFrom-Json)){
    $p="$c/$($change.File)"
    $hash=(Get-FileHash $p).Hash
    if($hash -ceq $change.Target){continue}
    if($hash -cne $change.Source){throw 'Unrecognized navigator revision'}
    Copy-Item -LiteralPath $p -Destination $dir
    $s=[IO.File]::ReadAllText($p)
    [IO.File]::WriteAllText($p,$s.Remove($change.Offset,$change.Remove).Insert($change.Offset,$change.Insert),[Text.UTF8Encoding]::new($change.Bom))
    if((Get-FileHash $p).Hash -cne $change.Target){throw 'Navigator update failed'}
}
$name='HerosAdventureCoop.QA.TitleDialogs.dll'
if((Get-FileHash "$mod/withdrawal/qa/title/bin/$name").Hash -cne 'ED1126D5FE7E003092CA58D2C96C942CD58920530F3E80A9D00F1EA57EA71D45'){throw 'Wrong title helper'}
Copy-Item "$mod/withdrawal/qa/title/bin/$name","$mod/withdrawal/qa/title/Install-TitleGuest.ps1" $c
$title=[IO.File]::ReadAllText("$c/Install-TitleGuest.ps1")
$title=$title.Replace('TheLastGame GSE 0.9.6 disposable withdrawal','TheLastGame GSE 0.9.5 disposable host deposit')
[IO.File]::WriteAllText("$c/Install-FundingTitleGuest.ps1",$title,[Text.UTF8Encoding]::new($true))
$from|Set-Content "$c/withdrawal-case-candidate.txt" -Encoding ascii
$p="$c/Recovery-Guest.ps1"
$s=[IO.File]::ReadAllText($p)
if(!$s.Contains("'title97'")){
    Copy-Item $p "$dir/Recovery-Guest.ps1"
    $anchor="    if(`$operation -ceq 'retain')"
    if(!$s.Contains($anchor)){throw 'Missing funding operation dispatcher'}
    $s=$s.Replace($anchor,('    if($operation -ceq ''title97''){& "$PSScriptRoot/Install-FundingTitleGuest.ps1" -Tag $Tag;return}'+[Environment]::NewLine+$anchor))
    $s=$s.Replace('if($Mode -ceq ''deploy''){&','if($Mode -ceq ''deploy''){& "$PSScriptRoot/Install-FundingTitleGuest.ps1" -Tag ''000''; &')
    [IO.File]::WriteAllText($p,$s,[Text.UTF8Encoding]::new($true))
}
