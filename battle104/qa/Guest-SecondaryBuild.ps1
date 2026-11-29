param([Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Tag)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or (Get-Process Wulin -ErrorAction SilentlyContinue) -or
   @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Need stopped clients in the isolated lab'}
$c=Get-Content "$PSScriptRoot/secondary-build.json" -Raw|ConvertFrom-Json
if($c.Post -cnotmatch '^\d{3}$' -or $c.Pilot -cnotmatch '^[0-9A-F]{64}$'){throw 'Incomplete first capture'}
$evidence=Get-Content "C:/HeroResults/battle104-verdict.json" -Raw|ConvertFrom-Json
if($evidence.Status -cne 'PASS' -or $evidence.Pilot -cne $c.Pilot -or $evidence.Index.Post -cne $c.Post){throw 'Persist the primary victory first'}
$seed="$PSScriptRoot/test-slots"
function Verify($file,$hash){if($hash -cnotmatch '^[0-9A-F]{64}$' -or (Get-FileHash -LiteralPath $file).Hash -cne $hash){throw "Changed input $file"}}
Verify "$seed/manifest.json" 'DD220DA07E25553919E616CB3120557F226C8849F9D929284BC333A12171B987'
$source=@((Get-Content "$seed/manifest.json" -Raw|ConvertFrom-Json).Members|Where-Object Role -ceq 'Join')
$post=Get-Content "C:/HeroResults/npc99-$($c.Post)-Join/slot.json" -Raw|ConvertFrom-Json
$slot='C:\Users\HeroJoin\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0'
for($dir=Get-Item -LiteralPath $slot;$dir;$dir=$dir.Parent){if($dir.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked role path'}}
if($post.Count -ne 16 -or $source.Count -ne 16 -or @(Get-ChildItem $slot -Force).Count -ne 16 -or
   @(Compare-Object $source $post -Property File).Count -or @($source.File|Sort-Object -Unique).Count -ne 16){throw 'Incomplete native slot'}
$dest="C:/HeroResults/rank-one-$Tag"
if(Test-Path $dest){throw 'Existing secondary checkpoint'}
[void][IO.Directory]::CreateDirectory("$dest/rank-two-Save0")
$obs='HerosAdventureCoop.QA.NpcActions.dll'
$rankOneObserver="$PSScriptRoot/rank-one-observer.dll"
Verify $rankOneObserver '73BF214A44FB681A52337B2DF083948E04E9A5B43A4E3EDA3C4CAF072FEDCECA'
foreach($role in 'Host','Join'){
    $plugins="C:/HeroDual/$role/BepInEx/plugins"
    Verify "$plugins/HerosAdventureCoop.BattlePilot.dll" $c.Pilot
    Verify "$plugins/$obs" $c.PreviousObserver
}
foreach($row in $post){
    if($row.File -cnotmatch '^SaveObject\w+\.save$'){throw 'Invalid native slot member'}
    $f=Get-Item -LiteralPath "$slot/$($row.File)"
    if($f.PSIsContainer -or $f.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Incorrect slot member'}
    Verify $f.FullName $row.SHA256
    [IO.File]::Copy($f.FullName,"$dest/rank-two-Save0/$($row.File)")
    Verify "$dest/rank-two-Save0/$($row.File)" $row.SHA256
}
foreach($row in $source){Verify "$seed/Join/Save0/$($row.File)" $row.SHA256}
foreach($row in $source){
    [IO.File]::Copy("$seed/Join/Save0/$($row.File)","$slot/$($row.File)",$true)
    Verify "$slot/$($row.File)" $row.SHA256
}
foreach($role in 'Host','Join'){
    $dll="C:/HeroDual/$role/BepInEx/plugins/$obs"
    [IO.File]::Copy($dll,"$dest/$role-original-observer.dll")
    [IO.File]::Copy($rankOneObserver,$dll,$true)
    Verify $dll '73BF214A44FB681A52337B2DF083948E04E9A5B43A4E3EDA3C4CAF072FEDCECA'
}
$c|ConvertTo-Json|Set-Content "$dest/restored.json" -Encoding UTF8
