param([ValidateSet('forest','loadforest','temple','search')][string]$Mode,[string]$Tag)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Offline disposable guest required'}
$parent='C:\Users\HeroJoin\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930'
$slot="$parent/Save0";$backup="$parent/Temple098";$g='C:\HeroDual\Join'
$pin=(Get-Content "$PSScriptRoot/qa98.json" -Raw|ConvertFrom-Json).Candidate
if((Get-FileHash "$g/BepInEx/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $pin){throw 'Wrong game build'}
$games=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq "$g\Wulin.exe")
if($Mode -in 'forest','temple'){
 if($games.Count){throw 'Stop disposable Join before profile switch'}
 $expected='C:\Users\HeroJoin\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930'
 if((Resolve-Path -LiteralPath $parent).Path -cne $expected -or (Resolve-Path -LiteralPath $slot).Path -cne "$expected\Save0"){throw 'Unexpected disposable slot'}
 for($node=Get-Item -LiteralPath $slot;$node;$node=$node.Parent){if($node.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected profile redirection'}}
 foreach($name in 'Temple098','Forest098-stage','Forest098-finished'){if([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath("$parent/$name")) -cne $expected){throw 'Unexpected destination'}}
 if($Mode -eq 'temple'){
    if(!(Test-Path $backup) -or (Test-Path "$parent/Forest098-finished")){throw 'No unique retained checkpoint'}
    [IO.Directory]::Move($slot,"$parent/Forest098-finished");[IO.Directory]::Move($backup,$slot);return
 }
 if((Test-Path $backup) -or (Test-Path "$parent/Forest098-stage")){throw 'Switch already attempted'}
 $s="$PSScriptRoot/personal-forest";$man=Get-Content "$s/manifest.json" -Raw|ConvertFrom-Json
 $rows=@($man.Members|Where-Object Role -ceq Join)
 if($rows.Count -ne 16 -or $man.SteamDLL -cne '42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431'){throw 'Unexpected alternate native fixture'}
 [void][IO.Directory]::CreateDirectory("$parent/Forest098-stage")
 foreach($row in $rows){
    if($row.File -cnotmatch '^SaveObject[A-Za-z]+\.save$' -or (Get-FileHash "$s/Join/Save0/$($row.File)").Hash -cne $row.SHA256){throw 'Wrong forest file'}
    Copy-Item "$s/Join/Save0/$($row.File)" "$parent/Forest098-stage/$($row.File)"
 }
 $bot='HerosAdventureCoop.QA.PersonalLootBot.dll'
 if((Get-FileHash "$PSScriptRoot/$bot").Hash -cne '31DCF871151F50E939DC974D3050ED4146EB1BE68A49436ED75EC072622511E3'){throw 'Unknown native search helper'}
 if(!(Test-Path "$g/BepInEx/plugins/$bot")){Copy-Item "$PSScriptRoot/$bot" "$g/BepInEx/plugins/$bot"}
 [IO.Directory]::Move($slot,$backup);[IO.Directory]::Move("$parent/Forest098-stage",$slot)
 return
}
$limit=[datetime]::UtcNow.AddSeconds(45)
while(!$games.Count -and [datetime]::UtcNow -lt $limit){Start-Sleep 1;$games=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq "$g\Wulin.exe")}
if($games.Count -ne 1){throw 'Missing Join'}
$id=$games[0].Id
if($Mode -eq 'search'){
 & "$PSScriptRoot/Loot-Guest.ps1" -Role Join -Tag $Tag -Mode click
 return
}
$honor="C:\Users\HeroJoin\AppData\Local\HeroCoopQA98\qa-load-$id.request"
[IO.File]::WriteAllText($honor,'1400')
& "$PSScriptRoot/Navigate-Guest.ps1" -Action load -Role Join -Map 1400
$limit=[datetime]::UtcNow.AddSeconds(160)
do{
 if(Test-Path "$g/BepInEx/LogOutput.log"){
  $logs=Get-Content "$g/BepInEx/LogOutput.log" -Raw
  if($logs -match "COLLECTIBLE QA state .* pid=$id .*map=1400 .*control=True"){return}
 }
 Start-Sleep 1
}while([datetime]::UtcNow -lt $limit)
throw 'Forest roaming not observed in native Join'
