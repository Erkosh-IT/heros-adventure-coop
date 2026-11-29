$ErrorActionPreference='Stop'
if($PSScriptRoot -ne 'C:\HeroSmoke' -or $env:USERNAME -ne 'WDAGUtilityAccount'){throw 'Guest only'}
$rows=foreach($role in 'Host','Join'){
    $base="C:\Users\Hero$role\AppData\LocalLow\DefaultCompany\Wulin"
    $slot=@(Get-ChildItem -LiteralPath $base -Directory -Recurse|Where-Object Name -eq 'Save0')
    if($slot.Count -ne 1){throw 'Expected isolated manual slot'}
    foreach($f in Get-ChildItem -LiteralPath $slot[0].FullName -File -Recurse){
        [pscustomobject]@{Role=$role;Relative=$f.FullName.Substring($slot[0].FullName.Length+1);Bytes=$f.Length}
    }
}
$rows |ConvertTo-Json|Set-Content 'C:\HeroResults\slot-inventory.json'
