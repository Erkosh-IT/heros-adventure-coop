param([Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role)
$ErrorActionPreference='Stop'
if($PSScriptRoot -ne 'C:\HeroDual' -or $env:USERNAME -ne "Hero$Role" -or [Environment]::GetFolderPath('UserProfile') -ne "C:\Users\Hero$Role"){throw 'Guest player only'}
. "$PSScriptRoot\SlotFiles.ps1"
$seed="C:\HeroDual\test-slots\$Role\Save0"
$m=Get-Content 'C:\HeroDual\test-slots\manifest.json' -Raw|ConvertFrom-Json
if($m.Scope -ne 'guest-generated TheLastGame QA Save0' -or $m.SteamDLL -ne '42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431'){throw 'Wrong seed manifest'}
$base="C:\Users\Hero$Role\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930"
$target=Join-Path $base 'Save0';$temp=Join-Path $base 'CoopQA.pending'
if((Test-Path $target) -or (Test-Path $temp)){throw 'A fresh profile without a manual slot is required'}
[void][IO.Directory]::CreateDirectory($temp)
foreach($f in GetSlotMembers $seed){
    $row=@($m.Members|Where-Object {$_.Role -ceq $Role -and $_.File -ceq $f.Name})
    if($row.Count -ne 1 -or $row[0].Bytes -ne $f.Length){throw 'Unexpected checkpoint member'}
    $dst=Join-Path $temp $f.Name;Copy-Item -LiteralPath $f.FullName -Destination $dst
    if((Get-FileHash -LiteralPath $dst).Hash -ne $row[0].SHA256){throw 'Restore hash mismatch'}
}
[IO.Directory]::Move($temp,$target)
[pscustomobject]@{Role=$Role;Profile=[Environment]::GetFolderPath('UserProfile');Files=@(GetSlotMembers $seed).Count;Slot=$target;GameHash=(Get-FileHash -LiteralPath (Join-Path $target 'SaveObjectGame.save')).Hash;SeedUtc=$m.Utc;RestoredUtc=[datetime]::UtcNow.ToString('o')}|ConvertTo-Json|Set-Content "C:\HeroDual\$Role\slot-restored.json"
