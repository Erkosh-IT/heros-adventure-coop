param([Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Tag)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or (Get-Process Wulin -ErrorAction SilentlyContinue) -or
   @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Stopped games in offline disposable guest required'}
$pin=(Get-Content "$PSScriptRoot/npc99.json" -Raw|ConvertFrom-Json).Candidate
$seedPin='DD220DA07E25553919E616CB3120557F226C8849F9D929284BC333A12171B987'
$bot='HerosAdventureCoop.QA.PersonalLootBot.dll'
$botPin='31DCF871151F50E939DC974D3050ED4146EB1BE68A49436ED75EC072622511E3'
if((Get-FileHash "$PSScriptRoot/test-slots/manifest.json").Hash -cne $seedPin -or (Get-FileHash "$PSScriptRoot/$bot").Hash -cne $botPin){throw 'Unknown fixture or native pickup driver'}
$dest="C:\HeroResults\regression99-$Tag"
if(Test-Path $dest){throw 'Preserve the existing regression checkpoint'}
$null=[IO.Directory]::CreateDirectory($dest)
$roles='Host','Join';$new=[guid]::NewGuid().ToString('D');$campaigns=@();$configs=@{}
foreach($role in $roles){
    $be="C:\HeroDual\$role\BepInEx"
    if((Get-FileHash "$be/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $pin){throw 'Unexpected installed build'}
    $cfg="$be/config/local.herosadventure.coop.diagnostics.cfg";$text=[IO.File]::ReadAllText($cfg)
    $matches99=[regex]::Matches($text,'(?m)^CampaignId = ([a-fA-F0-9-]{36})\r?$')
    if($matches99.Count -ne 1){throw 'Ambiguous prior campaign'}
    $campaigns+=([guid]::Parse($matches99[0].Groups[1].Value)).ToString('D')
    if(Test-Path "$cfg.before-j-$Tag"){throw 'Preserve existing role configuration'}
    $configs[$role]=$cfg
    $slot="C:\Users\Hero$role\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"
    for($d=Get-Item -LiteralPath $slot;$d;$d=$d.Parent){if($d.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked native save path'}}
    $save=[IO.Directory]::CreateDirectory("$dest/$role/Save0").FullName
    $rows=@(Get-ChildItem -LiteralPath $slot -Force|ForEach-Object {
        if($_.PSIsContainer -or $_.Name -cnotmatch '^SaveObject\w+\.save$' -or $_.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unknown save member'}
        $copy=Join-Path $save $_.Name;[IO.File]::Copy($_.FullName,$copy)
        $hash=(Get-FileHash $_.FullName).Hash;if((Get-FileHash $copy).Hash -cne $hash){throw 'Native checkpoint changed'}
        [pscustomobject]@{File=$_.Name;Bytes=$_.Length;SHA256=$hash}
    })
    if($rows.Count -ne 16){throw 'Incomplete pre-regression dialogue checkpoint'}
    $rows|ConvertTo-Json|Set-Content "$dest/$role/slot.json" -Encoding UTF8
}
if($campaigns[0] -cne $campaigns[1]){throw 'Unpaired source campaigns'}
$joinBot="C:\HeroDual\Join\BepInEx\plugins\$bot"
if(Test-Path $joinBot){
    $check=(Get-FileHash $joinBot).Hash
    if($check -ceq '9603297D20610734295A1EB3B1EC036F7D7533C6EDD68E6B10547CF850770F9A'){[IO.File]::Move($joinBot,"$joinBot.before-j-$Tag")}
    elseif($check -cne $botPin){throw 'Unknown disposable Join search helper'}
}
if(!(Test-Path $joinBot)){[IO.File]::Copy("$PSScriptRoot/$bot",$joinBot)}
if((Get-FileHash $joinBot).Hash -cne $botPin){throw 'Search helper changed'}
# The established seed switch verifies normal process exits and all 32 native files and retains the previous slots.
& "$PSScriptRoot/Select-Seed.ps1" -Seed shrine -Tag $Tag -Campaign same
foreach($role in $roles){
    $cfg=$configs[$role];[IO.File]::Copy($cfg,"$cfg.before-j-$Tag")
    $text=[IO.File]::ReadAllText($cfg)
    [IO.File]::WriteAllText($cfg,[regex]::Replace($text,'(?m)^CampaignId = [a-fA-F0-9-]{36}',"CampaignId = $new"))
}
@{Candidate=$pin;Campaign=$new;PriorCampaign=$campaigns[0];Seed=$seedPin;SearchBot=$botPin;PreviousNativeMembers=32}|ConvertTo-Json|Set-Content "$dest/restore.json" -Encoding UTF8
