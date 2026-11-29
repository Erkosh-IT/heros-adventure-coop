param([ValidateSet('request','install')][string]$Mode='request',[ValidateSet('Host','Join')][string]$Role='Host')
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Isolated guest controller required'}
$lab=Get-Content "$PSScriptRoot/recovery-lab.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.6 disposable withdrawal' -or @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {
    $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
}).Count){throw 'Expected offline deposit lab'}
$be="C:\HeroDual\$Role\BepInEx"
$pins='30486BFED4C4B01A3C86D39316A1087008C226020AD1B24905B2126990F213B0'
$name='HerosAdventureCoop.QA.TransferInput.dll'
$installed="$be/plugins/$name"
$plugin="$be/plugins/HerosAdventureCoop.Diagnostics.dll"
if((Get-FileHash $plugin).Hash -cne $lab.Candidate){throw 'Unexpected production candidate'}
$ps=@(Get-Process Wulin -ErrorAction SilentlyContinue |Where-Object Path -ieq "C:\HeroDual\$Role\Wulin.exe")
if($Mode -ceq 'install'){
    if($ps.Count -or (Get-FileHash "$PSScriptRoot/$name").Hash -cne $pins){throw 'Stopped Host and pinned helper required'}
    if(Test-Path -LiteralPath $installed){if((Get-FileHash $installed).Hash -cne $pins){throw 'Unknown existing QA helper'}}else{Copy-Item -LiteralPath "$PSScriptRoot/$name" -Destination $installed}
    return
}
if($ps.Count -ne 1 -or (Get-FileHash $installed).Hash -cne $pins){throw 'No isolated Host with verified QA input'}
$p=$ps[0]
$cfg=Get-Content "$be/config/local.herosadventure.coop.diagnostics.cfg"
function Value([string]$key){$x=@($cfg|Where-Object {$_.StartsWith("$key = ",[StringComparison]::Ordinal)});if($x.Count -ne 1){throw "Invalid config $key"};$x[0].Substring($key.Length+3).Trim()}
$campaign=([guid](Value 'CampaignId')).ToString('N')
if((Value 'Mode') -cne $Role -or (Value 'IPv4') -cne '127.0.0.1' -or
    !(Select-String -LiteralPath "$be/LogOutput.log" -SimpleMatch "DEPOSIT INPUT READY pid=$($p.Id) campaign=$campaign candidate=$($lab.Candidate)" -Quiet)){throw 'QA input not ready on this campaign and process'}
$secret=Value 'SessionToken'
if($secret -cnotmatch '^[0-9a-fA-F]{32}$'){throw 'Invalid session key'}
$key=New-Object byte[] 16
for($i=0;$i -lt $key.Length;$i++){$key[$i]=[Convert]::ToByte($secret.Substring($i*2,2),16)}
$nonce=[guid]::NewGuid().ToString('N')
$expiry=[datetime]::UtcNow.AddSeconds(45).Ticks
$body="transfer-$Role/$campaign/$($lab.Candidate)/$($p.Id)/$nonce/$expiry"
$mac=New-Object Security.Cryptography.HMACSHA256
try{$mac.Key=$key;$tag=[BitConverter]::ToString($mac.ComputeHash([Text.Encoding]::ASCII.GetBytes($body))).Replace('-','')}finally{$mac.Dispose();[Array]::Clear($key,0,$key.Length)}
$path="$be/qa-deposit-input-$($p.Id)"
if(Test-Path -LiteralPath $path){throw 'An input request is pending'}
[IO.File]::WriteAllLines("$path.$nonce.tmp",[string[]]@($body,$tag),[Text.Encoding]::ASCII)
[IO.File]::Move("$path.$nonce.tmp",$path)
$until=[datetime]::UtcNow.AddSeconds(46)
while(!(Test-Path "$path.$nonce.claimed")){if($p.HasExited -or [datetime]::UtcNow -gt $until){throw 'Host did not consume this QA request'};Start-Sleep -Milliseconds 150}
