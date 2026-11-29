param([Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$Next)
$ErrorActionPreference='Stop'
$old='1FD27AE673CF6857066F29DE083F742EE9A76DA8174B52D6A15ECAFCBB654E5F'
if($PSScriptRoot -cne 'C:\HeroSmoke\pickup-update' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or $Next -ceq $old){throw 'Stopped guest experiment required'}
if(Get-Process -Name Wulin -ErrorAction SilentlyContinue){throw 'Both games must exit normally first'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Network enabled'}
$release=Get-Content C:\HeroSmoke\character-release.json -Raw|ConvertFrom-Json
$initialPath="$PSScriptRoot/pickup-dual-preflight.json"
if((Get-FileHash $initialPath).Hash -cne '267E2CCAE046BD3ABA3D9DE5D92BFBF577408DD38136B7E7B032349A2DE0B7E5'){throw 'Wrong HostFirst preflight fingerprint'}
$initial=Get-Content $initialPath -Raw|ConvertFrom-Json
if($initial.Case -cne 'HostFirst' -or $initial.PluginSHA256 -cne $old -or
   ($release.Case -and $release.Case -cne $initial.Case) -or $release.SHA256 -cne $old -or
   $initial.GuestScriptSHA256 -cne (Get-FileHash 'C:\HeroSmoke\Guest.ps1').Hash){throw 'Wrong initial case, guest script or binary'}
$dll='HerosAdventureCoop.Diagnostics.dll'
$src="$PSScriptRoot\$Next\$dll"
if((Get-FileHash $src).Hash -cne $Next -or [Reflection.AssemblyName]::GetAssemblyName($src).Version -ne [version]'0.9.0.0'){throw 'Unknown candidate'}
$updates=foreach($role in 'Host','Join'){
    $game="C:\HeroDual\$role"
    $proc=Get-ChildItem "$game\process-*.json" -File | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    $p=Get-Content $proc.FullName -Raw|ConvertFrom-Json
    $dst="$game\BepInEx\plugins\$dll"
    $rollback="$game\pickup-before-$Next.dll.bak"
    if($p.Account -cne "Hero$role" -or $p.Profile -cne "C:\Users\Hero$role" -or
       (Get-Content "$game\exit-$($p.Attempt).txt" -Raw) -notmatch '^exit=0 ' -or
       (Get-FileHash $dst).Hash -cne $old -or (Test-Path $rollback)){throw "Unexpected stopped $role"}
    foreach($f in 'Wulin.exe','GameAssembly.dll','Wulin_Data\Plugins\x86_64\steam_api64.dll'){
        if((Get-FileHash -LiteralPath "$game\$f").Hash -cne (Get-FileHash -LiteralPath "C:\HeroInput\$f").Hash){throw "$role fingerprint mismatch: $f"}
    }
    [pscustomobject]@{Role=$role;StoppedPID=$p.PID;Old=$old;Next=$Next;Destination=$dst;Rollback=$rollback}
}
$done=@()
try{
    foreach($update in $updates){
        $dst=$update.Destination
        $pending="$dst.pending"
        if(Test-Path $pending){throw 'Pending update exists'}
        Copy-Item -LiteralPath $src -Destination $pending
        if((Get-FileHash $pending).Hash -cne $Next){throw 'Candidate copy mismatch'}
        [IO.File]::Replace($pending,$dst,$update.Rollback)
        $done+=$update
        if((Get-FileHash $dst).Hash -cne $Next -or (Get-FileHash $update.Rollback).Hash -cne $old){throw 'Candidate replacement mismatch'}
    }
    $updates|ConvertTo-Json|Set-Content "C:\HeroResults\pickup-update-$Next.json" -Encoding UTF8
}catch{
    foreach($u in $done){Copy-Item -LiteralPath $u.Rollback -Destination $u.Destination -Force}
    throw
}
