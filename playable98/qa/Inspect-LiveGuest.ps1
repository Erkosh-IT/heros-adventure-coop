param([ValidateSet('Host','Join')][string]$Role)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Offline lab only'}
$c=Get-Content "$PSScriptRoot/qa98.json" -Raw|ConvertFrom-Json
$be="C:\HeroDual\$Role\BepInEx"
if((Get-FileHash "$be/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $c.Candidate){throw 'Unknown candidate'}
$dest="C:\HeroResults\live98-$Role"
$f=[IO.File]::Open("$be/LogOutput.log",'Open','Read',[IO.FileShare]'ReadWrite,Delete')
try{$reader=[IO.StreamReader]::new($f);try{$s=$reader.ReadToEnd()}finally{$reader.Dispose()}}finally{$f.Dispose()}
$s -split '\r?\n'|Where-Object {$_ -notmatch '(?i)password|sessiontoken' }|Select -Last 100|Set-Content "$dest.log" -Encoding UTF8
Get-ChildItem "C:\Users\Hero$Role\AppData\Local\HeroCoopQA98" -File -ErrorAction SilentlyContinue|Select Name,Length|ConvertTo-Json|Set-Content "$dest.json"
