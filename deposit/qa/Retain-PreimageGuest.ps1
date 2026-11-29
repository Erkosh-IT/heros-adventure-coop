param([ValidateSet('retain','restore')][string]$Mode,[ValidatePattern('^\d{3}$')][string]$Tag)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or (Get-Process Wulin -ErrorAction SilentlyContinue)){throw 'Stopped disposable guest required'}
$lab=Get-Content "$PSScriptRoot/recovery-lab.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.5 disposable host deposit' -or @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {
    $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
}).Count){throw 'Wrong lab'}
. "$PSScriptRoot/SlotFiles.ps1"
$root='C:\HeroDual\deposit-preimage'
$written=(Get-Content "$PSScriptRoot/retained-from.txt" -Raw).Trim()
if($written -cnotmatch '^\d{3}$' -or [int]$Tag -le [int]$written){throw 'Expected captured native save'}
function MatchFiles($path,$role,$manifest){
    $files=@(GetSlotMembers $path)
    if($files.Count -ne 16 -or $manifest.Count -ne 16){throw 'Incomplete native save'}
    foreach($f in $files){
        $expected=@($manifest|Where-Object File -ceq $f.Name)
        if($expected.Count -ne 1 -or $f.Length -ne $expected[0].Bytes -or (Get-FileHash $f.FullName).Hash -cne $expected[0].SHA256){throw "Member mismatch $role $($f.Name)"}
    }
}
if($Mode -eq 'retain'){
    if(Test-Path $root){throw 'Retained checkpoint already exists'}
    [void][IO.Directory]::CreateDirectory($root)
}
foreach($role in 'Host','Join'){
    $game="C:\HeroDual\$role"
    $active="C:\Users\Hero$role\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"
    $proc=Get-Content (Get-ChildItem "$game/process-*.json" -File|Sort-Object LastWriteTimeUtc|Select-Object -Last 1).FullName -Raw|ConvertFrom-Json
    if($proc.Account -cne "Hero$role" -or $proc.Profile -cne "C:\Users\Hero$role" -or
        (Get-Content "$game/exit-$($proc.Attempt).txt" -Raw) -notmatch '^exit=0 ' -or (Get-Item $active).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected stopped role or slot path'}
    $build=Get-Content "C:\HeroResults/qa-$written-$role/build.json" -Raw|ConvertFrom-Json
    if($build.CandidateSHA256 -cne $lab.Candidate -or $build.Profile -cne $proc.Profile -or ($Mode -ceq 'retain' -and $build.PID -ne $proc.PID)){throw 'Preimage process or candidate mismatch'}
    $manifest=Get-Content "C:\HeroResults/qa-$written-$role/slot.json" -Raw|ConvertFrom-Json
    $retained="$root/$role"
    if($Mode -ceq 'retain'){
        MatchFiles $active $role $manifest
        Copy-Item -LiteralPath $active -Destination $retained -Recurse
        MatchFiles $retained $role $manifest
    }else{
        MatchFiles $retained $role $manifest
        $pending="$active.deposit-pending-$Tag"
        $backup="$game/stopped-positive-slot-$Tag"
        if((Test-Path $pending) -or (Test-Path $backup)){throw 'Previous restore attempt'}
        Copy-Item -LiteralPath $retained -Destination $pending -Recurse
        MatchFiles $pending $role $manifest
        [IO.Directory]::Move($active,$backup)
        try{[IO.Directory]::Move($pending,$active)}catch{[IO.Directory]::Move($backup,$active);throw}
        MatchFiles $active $role $manifest
    }
}
@{Operation=$Mode;Source=$written;Tag=$Tag;MembersPerRole=16;Candidate=$lab.Candidate}|ConvertTo-Json|Set-Content "C:\HeroResults/deposit-preimage-$Mode-$Tag.json"
