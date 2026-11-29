$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or
    @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {
        $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
    }).Count -or (Get-Process Wulin -ErrorAction SilentlyContinue)){throw 'Both isolated roles must be stopped'}
$lab=Get-Content "$PSScriptRoot/recovery-lab.json" -Raw|ConvertFrom-Json
$spec=Get-Content "$PSScriptRoot/repin.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.5 disposable host deposit' -or $spec.From -cne $lab.Candidate -or $spec.To -cnotmatch '^[A-F0-9]{64}$' -or $spec.From -ceq $spec.To){throw 'Unknown transition'}
$name='HerosAdventureCoop.Diagnostics.dll'
$src="$PSScriptRoot/repin-$($spec.To)/$name"
if((Get-FileHash $src).Hash -cne $spec.To -or [Reflection.AssemblyName]::GetAssemblyName($src).Version -ne [version]'0.9.5.0'){throw 'Revised pin mismatch'}
$destinations=foreach($role in 'Host','Join'){
    $d="C:\HeroDual\$role\BepInEx\plugins\$name"
    if((Get-FileHash $d).Hash -cne $spec.From -or (Test-Path "$d.$($spec.From).backup")){throw "Unexpected previous $role plugin"}
    $d
}
foreach($d in $destinations){
    $pending="$d.$($spec.To).pending"
    if(Test-Path $pending){throw 'Previous attempt exists'}
    Copy-Item -LiteralPath $src -Destination $pending
    if((Get-FileHash $pending).Hash -cne $spec.To){throw 'Bad pending copy'}
    [IO.File]::Replace($pending,$d,"$d.$($spec.From).backup")
}
foreach($d in $destinations){if((Get-FileHash $d).Hash -cne $spec.To){throw 'Incomplete transition'}}
$spec|ConvertTo-Json|Set-Content "C:\HeroResults\repinned-$($spec.To).json"
