[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role,
    [Parameter(Mandatory)][ValidateSet('load','open','close','snapshot','deposit','withdraw')][string]$Action,
    [Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$CandidateHash,
    [ValidateRange(1,99)][int]$Quantity=1,[ValidateRange(10,220)][int]$TimeoutSeconds=160)
$ErrorActionPreference='Stop'
$game="C:\HeroDual\$Role"
$offline=$env:USERNAME -ceq 'WDAGUtilityAccount' -and $PSScriptRoot -ceq 'C:\HeroSmoke'
if(!$offline -and ($env:USERNAME -ine "Hero$Role" -or [Environment]::GetFolderPath('UserProfile') -ine "C:\Users\Hero$Role")){throw 'Dedicated test identity required'}
$startup=[datetime]::UtcNow.AddSeconds(40)
do{
    $proc=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq "$game\Wulin.exe")
    if($proc.Count -or [datetime]::UtcNow -ge $startup){break}
    Start-Sleep -Milliseconds 350
}while($true)
if($proc.Count -ne 1){throw "Expected one $Role game"}
$pid98=$proc[0].Id
if((Get-FileHash "$game/BepInEx/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $CandidateHash){throw 'Wrong runtime DLL'}
$rows=Get-Content "$game/BepInEx/config/local.herosadventure.coop.diagnostics.cfg"
function Value($key){$r=@($rows|Where-Object {$_.StartsWith($key+' = ',[StringComparison]::Ordinal)});if($r.Count -ne 1){throw "Invalid setting $key"};$r[0].Substring($key.Length+3).Trim()}
if((Value 'Mode') -ine $Role -or (Value 'IPv4') -cne '127.0.0.1'){throw 'Wrong role/network'}
$campaign=[guid]::Parse((Value 'CampaignId')).ToString('N')
$token=Value 'SessionToken'
if($token -notmatch '^[a-fA-F0-9]{32}$'){throw 'Unexpected pairing key'}
$nonce=[guid]::NewGuid().ToString('N')
$expiry=[DateTime]::UtcNow.AddSeconds($TimeoutSeconds).Ticks
$body="stash98/$Role/$campaign/$CandidateHash/$pid98/$nonce/$expiry/$Action/$Quantity"
[byte[]]$bytes=@(for($i=0;$i -lt 32;$i+=2){[Convert]::ToByte($token.Substring($i,2),16)})
$mac=[Security.Cryptography.HMACSHA256]::new($bytes)
try{$signature=[BitConverter]::ToString($mac.ComputeHash([Text.Encoding]::ASCII.GetBytes($body))).Replace('-','')}finally{$mac.Dispose()}
$dir="C:\Users\Hero$Role\AppData\Local\HeroCoopQA98"
$until=[DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
while(!(Test-Path $dir)){if($proc[0].HasExited -or [DateTime]::UtcNow -gt $until){throw 'QA adapter unavailable'};Start-Sleep -Milliseconds 500}
if((Get-Item $dir).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected QA data directory'}
$inbox="$dir/action-$pid98.request"
$tmp="$dir/$nonce.tmp"
[IO.File]::WriteAllLines($tmp,[string[]]@($body,$signature),[Text.Encoding]::ASCII)
[IO.File]::Move($tmp,$inbox)
while(!(Test-Path "$dir/$nonce.json") -or !(Test-Path "$dir/$nonce.png") -or (Get-Item "$dir/$nonce.png" -ErrorAction SilentlyContinue).Length -le 1024){
    if(Test-Path "$dir/$nonce.error"){throw (Get-Content "$dir/$nonce.error" -Raw)}
    if($proc[0].HasExited -or [DateTime]::UtcNow -gt $until){throw "No $Role native action readback for $Action $nonce"}
    Start-Sleep -Milliseconds 300
}
$result=Get-Content "$dir/$nonce.json" -Raw|ConvertFrom-Json
if($result.PID -ne $pid98 -or $result.Nonce -cne $nonce -or $result.Candidate -cne $CandidateHash -or $result.Role -cne $Role -or $result.Map -ne 1301 -or $result.Action -cne $Action){throw 'Action evidence differs'}
$result
