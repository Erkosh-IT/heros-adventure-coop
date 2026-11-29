[CmdletBinding()]
param([ValidateSet('FreshCandidate','Baseline','Candidate','Restore')][string]$Mode='Baseline')
$ErrorActionPreference='Stop'
if($env:USERNAME -ne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\HeroSmoke\performance'){throw 'Only the mapped control directory of the disposable Windows Sandbox is supported'}
if(Get-Process -Name Wulin -ErrorAction SilentlyContinue){throw 'Both game processes must exit first'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Guest networking is enabled'}
$old='82D253B086A03CA6ABB79708C4650BB3335B40DC5D61E1B06C708F0AD5976566'
$new='6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20'
$meter='5A60C5DBE69FF74BBCF570A39C9436F22CCA4F7960986AB7D80437F1E49EBEBC'
$dll='HerosAdventureCoop.Diagnostics.dll'
$sampler='HeroQa.FrameControl.dll'
$target=if($Mode -eq 'Baseline'){$old}else{$new}
function RequireHash($path,$hash){
    if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hash){throw "Unexpected SHA-256 at $path"}
}
function GuardPath([string]$path){
    $item=Get-Item -LiteralPath $path
    while($item){
        if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Linked guest target at $($item.FullName)"}
        if($item -is [IO.DirectoryInfo]){$item=$item.Parent}else{$item=$item.Directory}
    }
}
RequireHash "$PSScriptRoot\$target\$dll" $target
RequireHash "$PSScriptRoot\$sampler" $meter
$plan=@(foreach($role in 'Host','Join'){
    $game="C:\HeroDual\$role"
    $plugins="$game\BepInEx\plugins"
    $main=Join-Path $plugins $dll
    $tool=Join-Path $plugins $sampler
    GuardPath $main
    RequireHash "$game\Wulin.exe" 'BA881FE6FE0C49AD803D63617697D9AF3812005FC24C7179503962416B7B0174'
    RequireHash "$game\GameAssembly.dll" 'B1BC55217BBD30682DA9370C0A8FFEB7A5C8847618E9B529B42CC001996572D7'
    RequireHash "$game\Wulin_Data\il2cpp_data\Metadata\global-metadata.dat" 'D4042DDCC796967EB384442FCF38D7944C204D801B3629D19C0AF8E05C1EE763'
    RequireHash "$game\UnityPlayer.dll" '9F5135A3387BDC8E3B4E59F254194EE80DC262209DD2D0D0C2D9CAE3C5FD0F6E'
    RequireHash "$game\Wulin_Data\Plugins\x86_64\steam_api64.dll" '42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431'
    $prev=(Get-FileHash -LiteralPath $main).Hash
    if($prev -notin $old,$new){throw "$role has an unknown diagnostics release"}
    $had=Test-Path -LiteralPath $tool
    if($had){GuardPath $tool;RequireHash $tool $meter}
    if(Get-ChildItem -LiteralPath $plugins -File -Recurse -Filter '*.dll'|Where-Object {$_.FullName -notin $main,$tool}){throw "Unexpected plugin in $role"}
    $latest=Get-ChildItem -LiteralPath $game -Filter 'process-*.json' -File|Sort-Object LastWriteTimeUtc|Select-Object -Last 1
    if($Mode -eq 'FreshCandidate'){
        if($latest -or $had -or $prev -ne $new -or (Test-Path -Path "$game\exit-*.txt") -or (Test-Path -LiteralPath "$game\BepInEx\LogOutput.log")){throw "Expected a never-launched candidate-only $role guest copy"}
        RequireHash "C:\HeroPlugin\$dll" $new
        RequireHash 'C:\HeroInput\Wulin.exe' 'BA881FE6FE0C49AD803D63617697D9AF3812005FC24C7179503962416B7B0174'
    }else{
        if(!$latest){throw "Missing $role process receipt"}
        $entry=Get-Content -LiteralPath $latest.FullName -Raw|ConvertFrom-Json
        if($entry.Profile -ne "C:\Users\Hero$role" -or (Get-Content -LiteralPath "$game\exit-$($entry.Attempt).txt" -Raw) -notmatch '^exit=0 '){throw "Missing normal $role shutdown receipt"}
    }
    $cfg=Get-Content -LiteralPath "$game\BepInEx\config\local.herosadventure.coop.diagnostics.cfg" -Raw
    if($cfg -notmatch "(?m)^Mode\s*=\s*$role\s*$" -or $cfg -notmatch '(?m)^IPv4\s*=\s*127\.0\.0\.1\s*$' -or $cfg -notmatch '(?m)^Port\s*=\s*32181\s*$'){throw "Unexpected $role network configuration"}
    [pscustomobject]@{Role=$role;Main=$main;Tool=$tool;Before=$prev;HadSampler=$had}
})
function SetMain($p,$hash){
    if((Get-FileHash -LiteralPath $p.Main).Hash -eq $hash){return}
    $pending="$($p.Main).$([guid]::NewGuid().ToString('N')).pending"
    Copy-Item -LiteralPath "$PSScriptRoot\$hash\$dll" -Destination $pending
    RequireHash $pending $hash
    $retired="C:\HeroDual\$($p.Role)\frame-control-$([guid]::NewGuid().ToString('N')).retired"
    [IO.File]::Replace($pending,$p.Main,$retired)
    RequireHash $p.Main $hash
}
function SetMeter($p,[bool]$want){
    if(Test-Path -LiteralPath $p.Tool){
        RequireHash $p.Tool $meter
        if(!$want){Remove-Item -LiteralPath $p.Tool}
    }elseif($want){
        Copy-Item -LiteralPath "$PSScriptRoot\$sampler" -Destination $p.Tool
        RequireHash $p.Tool $meter
    }
}
$changed=@()
try{
    foreach($p in $plan){
        RequireHash "$PSScriptRoot\$($p.Before)\$dll" $p.Before
        $changed+=$p
        SetMain $p $target
        SetMeter $p ($Mode -ne 'Restore')
    }
}catch{
    foreach($p in $changed){SetMain $p $p.Before;SetMeter $p $p.HadSampler}
    throw
}
[pscustomobject]@{Utc=[datetime]::UtcNow.ToString('o');Mode=$Mode;Target=$target;SamplerInstalled=$Mode -ne 'Restore';Roles=$plan} |
    ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "C:\HeroResults\frame-control-$Mode-$([guid]::NewGuid().ToString('N')).json"
