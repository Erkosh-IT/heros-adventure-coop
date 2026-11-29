param([Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role)
$ErrorActionPreference='Stop'
if($env:USERNAME -ne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\HeroSmoke'){throw 'Only the disposable dual Sandbox may stage this fixture'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Guest networking enabled'}
$name='HerosAdventureCoop.QA.ForgeTravel.dll'
$source=Join-Path "$PSScriptRoot/fixture" $name
$pin=(Get-Content "$PSScriptRoot/fixture-sha256.txt" -Raw).Trim()
if($pin -notmatch '^[0-9A-F]{64}$' -or (Get-FileHash -LiteralPath $source).Hash -cne $pin){throw 'Wrong fixture fingerprint'}
$id=[Reflection.AssemblyName]::GetAssemblyName($source)
if($id.Name -cne 'HerosAdventureCoop.QA.ForgeTravel' -or $id.Version -ne [version]'0.9.0.0'){throw 'Wrong fixture identity'}
$game="C:\HeroDual\$Role"
if(@(Get-Process -Name Wulin -ErrorAction SilentlyContinue|Where-Object Path -eq "$game\Wulin.exe").Count){throw "Stop $Role before staging fixture"}
$to=Join-Path "$game\BepInEx\plugins" $name
if(Test-Path -LiteralPath $to){
    if((Get-FileHash -LiteralPath $to).Hash -cne $pin){throw 'A different fixture already exists'}
}else{Copy-Item -LiteralPath $source -Destination $to}
if((Get-FileHash -LiteralPath $to).Hash -cne $pin){throw 'Observer copy verification failed'}
