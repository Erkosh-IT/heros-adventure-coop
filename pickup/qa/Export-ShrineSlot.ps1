param([Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Tag)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Single-client Sandbox only'}
. "$PSScriptRoot/SlotFiles.ps1"
$role='Host'
$game='C:\HeroDual\Host'
if(Get-Process Wulin -ErrorAction SilentlyContinue){throw 'Stop the single game normally before exporting its QA slot'}
$latest=Get-ChildItem "$game/process-*.json"|Sort-Object LastWriteTimeUtc|Select-Object -Last 1
$receipt=Get-Content $latest.FullName -Raw|ConvertFrom-Json
if($receipt.Account -cne 'HeroHost' -or $receipt.Profile -cne 'C:\Users\HeroHost' -or
   (Get-Content "$game/exit-$($receipt.Attempt).txt" -Raw) -notmatch '^exit=0 '){throw 'Unexpected player profile or exit'}
$slot='C:\Users\HeroHost\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0'
$output=(New-Item -ItemType Directory "C:\HeroResults\shrine-slot-$Tag").FullName
$dest=(New-Item -ItemType Directory "$output/Save0").FullName
$files=foreach($f in GetSlotMembers $slot){
    $hash=(Get-FileHash $f.FullName).Hash
    $to=Join-Path $dest $f.Name;Copy-Item -LiteralPath $f.FullName -Destination $to
    if((Get-FileHash $to).Hash -cne $hash){throw 'Exported member hash mismatch'}
    [pscustomobject]@{File=$f.Name;Bytes=$f.Length;SHA256=$hash;ModifiedUtc=$f.LastWriteTimeUtc.ToString('o')}
}
[pscustomobject]@{Scope='offline single-game TheLastGame QA manual Save0';Profile=$receipt.Profile;
    Attempt=$receipt.Attempt;Utc=[datetime]::UtcNow.ToString('o');Members=@($files)} |
    ConvertTo-Json -Depth 4|Set-Content "$output/manifest.json" -Encoding UTF8
