param([ValidateSet('Host','Join')][string]$Role,[ValidatePattern('^\d{3}$')][string]$Tag,[string]$Mode)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Guest required'}
$lab=Get-Content "$PSScriptRoot/recovery-lab.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.4 disposable team stash' -or @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {
    $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
}).Count){throw 'Offline test guest required'}
$out='C:\HeroResults';$game="C:\HeroDual\$Role";$be="$game/BepInEx"
$campaign=[guid]::ParseExact((Get-Content "$PSScriptRoot/campaign.txt" -Raw).Trim(),'D').ToString('N')
$store="$be/coop-stash/$campaign";$ledger="$store/ledger.bin"
trap{$_|Out-String|Set-Content "$out/stash-$Tag-$Role-$Mode-error.txt";exit 1}
if($Mode -ceq 'waitready'){
    if($Role -cne 'Host'){throw 'Host controller required'}
    $operation=(Get-Content "$PSScriptRoot/stash-operation-$Tag.txt" -Raw).Trim()
    if($operation -ceq 'replay'){
        [IO.File]::WriteAllText("C:\HeroDual\stash-relay-replay",$Tag)
        return
    }
    if(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq "$game\Wulin.exe"){throw 'Stop Host for storage maintenance'}
    if($operation -ceq 'seal'){
        $cfg="$be/config/local.herosadventure.coop.diagnostics.cfg"
        $text=[IO.File]::ReadAllText($cfg);$pattern='(?m)^CreateIfMissing = (?:true|false)\s*$'
        if([regex]::Matches($text,$pattern).Count -ne 1 -or !(Test-Path -LiteralPath $ledger -PathType Leaf)){throw 'No known initialized campaign'}
        [IO.File]::WriteAllText($cfg,[regex]::Replace($text,$pattern,"CreateIfMissing = false"+[Environment]::NewLine))
        @{Campaign=$campaign;SHA256=(Get-FileHash $ledger).Hash;CreateIfMissing=$false}|ConvertTo-Json|Set-Content "$out/stash-sealed-$Tag.json"
    }elseif($operation -ceq 'corrupt'){
        if(!(Select-String -LiteralPath "$be/config/local.herosadventure.coop.diagnostics.cfg" -Pattern '^CreateIfMissing = false\s*$' -Quiet)){throw 'Host enrollment must be disabled'}
        $bytes=[IO.File]::ReadAllBytes($ledger)
        if($bytes.Length -lt 8 -or $bytes.Length -gt 65536){throw 'Unexpected ledger length'}
        $hash=(Get-FileHash $ledger).Hash
        $bytes[0]=$bytes[0] -bxor 0x01
        [IO.File]::WriteAllBytes($ledger,$bytes)
        @{Campaign=$campaign;Before=$hash;After=(Get-FileHash $ledger).Hash;ByteOffset=0;Length=$bytes.Length}|ConvertTo-Json|Set-Content "$out/stash-corrupted-$Tag.json"
    }else{throw 'Unknown guest test operation'}
    return
}
& "$PSScriptRoot/Loot-Guest.ps1" -Role $Role -Tag $Tag -Mode $Mode
if($Mode -ceq 'deploy'){
    Start-Process powershell -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File C:\HeroSmoke\Stash-Relay.ps1' -WindowStyle Hidden
    $until=[datetime]::UtcNow.AddSeconds(25)
    while(!(Test-Path 'C:\HeroDual\stash-relay-ready') -and [datetime]::UtcNow -lt $until){Start-Sleep -Milliseconds 250}
    if(!(Test-Path 'C:\HeroDual\stash-relay-ready')){throw 'No loopback relay'}
}elseif($Mode -ceq 'export'){
    $dest="$out/qa-$Tag-$Role"
    $files=@(if(Test-Path -LiteralPath $store){Get-ChildItem -LiteralPath $store -File|ForEach-Object{
        if($_.Length -gt 65536){throw 'Unexpected stash file size'}
        [pscustomobject]@{File=$_.Name;Bytes=$_.Length;SHA256=(Get-FileHash -LiteralPath $_.FullName).Hash;ModifiedUtc=$_.LastWriteTimeUtc.ToString('o')}
    }})
    @{Role=$Role;Campaign=$campaign;HasLedger=(Test-Path -LiteralPath $ledger);Files=$files}|ConvertTo-Json -Depth 3|Set-Content "$dest/stash-storage.json"
    Get-Content -LiteralPath "$be/LogOutput.log" |Where-Object {$_ -cmatch '\bSTASH ' }|Set-Content "$dest/stash-log.txt"
}
