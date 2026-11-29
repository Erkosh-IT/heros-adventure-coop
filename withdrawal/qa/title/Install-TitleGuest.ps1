param([Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Tag)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or (Get-Process Wulin -ErrorAction SilentlyContinue) -or
    @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {
        $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
    }).Count){throw 'Stopped isolated guest required'}
$lab=Get-Content "$PSScriptRoot/recovery-lab.json" -Raw|ConvertFrom-Json
$pin='ED1126D5FE7E003092CA58D2C96C942CD58920530F3E80A9D00F1EA57EA71D45'
$name='HerosAdventureCoop.QA.TitleDialogs.dll'
if($lab.Scope -cne 'TheLastGame GSE 0.9.6 disposable withdrawal' -or (Get-FileHash "$PSScriptRoot/$name").Hash -cne $pin){throw 'Unexpected title helper'}
foreach($s in 'Host','Join'){
    $be="C:\HeroDual\$s\BepInEx"
    $p="$be/plugins/$name"
    if((Get-FileHash "$be/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $lab.Candidate){throw 'Wrong role candidate'}
    if(!(Test-Path $p)){Copy-Item -LiteralPath "$PSScriptRoot/$name" -Destination $p}
    if((Get-FileHash $p).Hash -cne $pin){throw 'Installed title helper differs'}
    # A short-lived PID may belong to multiple game processes in a long guest run.
    # Both games have exited here. Archive old navigator inputs before another launch.
    $backup="C:\HeroDual\$s\title-qa-before-$Tag"
    if(Test-Path $backup){throw 'Title-helper stage previously used'}
    [void][IO.Directory]::CreateDirectory($backup)
    foreach($old in Get-ChildItem $be -File -Filter 'qa-load-*.request*'){
        if($old.Name -cmatch '^qa-load-\d+\.request(?:\.consumed)?$' -and !($old.Attributes -band [IO.FileAttributes]::ReparsePoint)){
            Move-Item -LiteralPath $old.FullName -Destination "$backup/$($old.Name)"
        }
    }
}
@{Candidate=$lab.Candidate;Observer=$pin;Scope='Explicit stock dialog callbacks while current native navigator request is outstanding';Tag=$Tag}|
    ConvertTo-Json|Set-Content "C:\HeroResults/title-helper-$Tag.json"
