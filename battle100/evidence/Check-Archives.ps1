param([Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../build").Path
$old=Get-Content -Raw "$root/withdrawal-0.9.6-8ad5e847/prior-binaries.json"|ConvertFrom-Json
$expected=@{}
foreach($row in $old){$expected[$row.Release]=$row.SHA256}
$expected['withdrawal-0.9.6-8ad5e847']='8AD5E84794FF42A6D54F3840B2EFB2603820BF399B2B0351703A9666F945DB10'
$expected['replay-0.9.7-8f46d67a']='8F46D67A287B214041BDA8CC3CC4A03F0906C05C83FFABB7BE6E10747FF2E8C6'
$expected['playable-0.9.8-2ab25ead']='2AB25EAD6AFC7D0391264BA7C8407EE23AED9553B1453703C15CD022BD1CAAC4'
$expected['npc-0.9.9-b671df0d']='B671DF0D281A4ED7FB34C11FE347AFCD21D40797776183F3D7C924B27DC0EEE4'
foreach($name in $expected.Keys){
    if ((Get-FileHash -LiteralPath "$root/$name/HerosAdventureCoop.Diagnostics.dll").Hash -cne $expected[$name]){throw "Different archived binary $name"}
}
$expected|ConvertTo-Json|Set-Content -Encoding UTF8 $OutputFile
"PASS $($expected.Count) archived DLLs"
