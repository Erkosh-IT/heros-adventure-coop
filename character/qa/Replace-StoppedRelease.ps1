param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$PreviousSHA256,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$CandidateSHA256
)
$ErrorActionPreference='Stop'
if($PSScriptRoot -ne 'C:\HeroSmoke' -or $env:USERNAME -ne 'WDAGUtilityAccount'){throw 'Guest only'}
$previous=$PreviousSHA256.ToUpperInvariant();$next=$CandidateSHA256.ToUpperInvariant()
$stem="C:\HeroResults\swap-$($next.Substring(0,12))"
$roles='Host','Join';$applied=@()
function Pin([string]$path,[string]$expected){
    if((Get-FileHash -LiteralPath $path).Hash -ne $expected){throw "Hash mismatch at $path"}
}
try{
    if($previous -eq $next){throw 'Identical candidate'}
    if(Get-Process -Name Wulin -ErrorAction SilentlyContinue){throw 'Close both games normally before changing their guest test copies'}
    if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Non-loopback adapter up'}
    $file='HerosAdventureCoop.Diagnostics.dll'
    $candidate="C:\HeroSmoke\candidates\$next\$file"
    Pin $candidate $next
    $assembly=[Reflection.AssemblyName]::GetAssemblyName($candidate)
    if($assembly.Name -ne 'HerosAdventureCoop.Diagnostics' -or $assembly.Version -ne [version]'0.8.0.0'){throw 'Wrong candidate assembly'}
    $pins=Get-Content 'C:\HeroSmoke\files.json' -Raw|ConvertFrom-Json
    $inspect=@($pins|Where-Object {$_.File -match '\.(dll|exe|dat)$'})
    if(!$inspect.Count){throw 'Missing input manifest'}
    $receipt=@();$backups=@{};$destinations=@{}
    foreach($role in $roles){
        $game="C:\HeroDual\$role"
        $dest=Join-Path "$game\BepInEx\plugins" $file
        $last=Get-ChildItem "$game\process-*.json" -File|Sort-Object LastWriteTimeUtc|Select-Object -Last 1
        if(!$last){throw "No run recorded for $role"}
        $row=Get-Content $last.FullName -Raw|ConvertFrom-Json
        $normal=(Get-Content "$game\exit-$($row.Attempt).txt" -Raw) -match '^exit=0 '
        if(!$normal -or $row.Profile -ne "C:\Users\Hero$role"){throw "Unexpected $role shutdown/profile"}
        foreach($p in $inspect){Pin (Join-Path $game $p.File) $p.SHA256}
        Pin $dest $previous
        $backup=Join-Path "C:\HeroDual\qa-rollback\$previous\$role" $file
        [void][IO.Directory]::CreateDirectory((Split-Path $backup))
        if(!(Test-Path $backup)){Copy-Item -LiteralPath $dest -Destination $backup}
        Pin $backup $previous
        $slots=@(Get-ChildItem "$($row.Profile)\AppData\LocalLow\DefaultCompany\Wulin" -Directory -Recurse | Where-Object Name -eq 'Save0')
        if($slots.Count -ne 1){throw "Expected one private test slot for $role"}
        $receipt+=[pscustomobject]@{Role=$role;Profile=$row.Profile;LastPID=$row.PID;NormalExit=$normal;PinnedRuntimeFiles=$inspect.Count;SlotPath=$slots[0].FullName;SlotGameSHA256=(Get-FileHash -LiteralPath (Join-Path $slots[0].FullName 'SaveObjectGame.save')).Hash}
        $destinations[$role]=$dest;$backups[$role]=$backup
    }
    foreach($role in $roles){
        $dest=$destinations[$role]
        $pending="$dest.$next.pending";$retired="C:\HeroDual\qa-rollback\$previous\$role\retired-$([guid]::NewGuid().ToString('N')).dll"
        Copy-Item -LiteralPath $candidate -Destination $pending
        Pin $pending $next
        [IO.File]::Replace($pending,$dest,$retired)
        $applied+=$role
        Pin $dest $next
        $frames="C:\HeroDual\$role\BepInEx\coop-diagnostics\character-qa"
        if(Test-Path -LiteralPath $frames){
            $archive="C:\HeroDual\qa-rollback\$previous\$role\frames-$([guid]::NewGuid().ToString('N'))"
            if((Resolve-Path -LiteralPath $frames).Path -ne $frames -or ((Get-Item -LiteralPath $frames).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Unexpected frame directory'}
            [IO.Directory]::Move($frames,$archive)
        }
    }
    [pscustomobject]@{Utc=[datetime]::UtcNow.ToString('o');FromSHA256=$previous;ToSHA256=$next;Version=$assembly.Version.ToString();Clients=$receipt;Status='VERIFIED_INSTALLED_GUEST_LOCAL'}|ConvertTo-Json -Depth 4|Set-Content "$stem.json"
}catch{
    $why=$_.Exception.Message
    foreach($role in $applied){Copy-Item -LiteralPath $backups[$role] -Destination $destinations[$role] -Force;Pin $destinations[$role] $previous}
    "$why"|Set-Content "$stem-error.txt"
    exit 1
}
