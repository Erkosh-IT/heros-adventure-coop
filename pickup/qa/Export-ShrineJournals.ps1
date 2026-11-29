param([Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Tag)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\HeroSmoke' -or
    (Get-Content "$PSScriptRoot/pickup-target.txt" -Raw).Trim() -cne '1301,11,23204' -or
    (Get-Process Wulin -ErrorAction SilentlyContinue)){throw 'Stopped offline shrine games required'}
$records=foreach($role in 'Host','Join'){
    $dir="C:\HeroDual\$role";$last=Get-ChildItem "$dir/process-*.json"|Sort-Object LastWriteTimeUtc|Select-Object -Last 1
    $process=Get-Content $last.FullName -Raw|ConvertFrom-Json
    if($process.Account -cne "Hero$role" -or (Get-Content "$dir/exit-$($process.Attempt).txt" -Raw) -notmatch '^exit=0 '){throw "Missing normal $role game exit"}
    $sources=@(Get-ChildItem "$dir/BepInEx/coop-pickup/*/$($role.ToLowerInvariant()).json" -File)
    if($sources.Count -ne 1 -or $sources[0].Length -gt 4096 -or ($sources[0].Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Unexpected $role journal"}
    $dest="C:\HeroResults\$Tag-$role-pickup-receipt.json"
    [IO.File]::Copy($sources[0].FullName,$dest,$false)
    $hash=(Get-FileHash $dest).Hash
    if($hash -ne (Get-FileHash $sources[0].FullName).Hash){throw 'Changed journal'}
    [pscustomobject]@{Role=$role;ProcessId=$process.PID;Attempt=$process.Attempt;File=(Split-Path $dest -Leaf);SHA256=$hash}
}
$records|ConvertTo-Json|Set-Content "C:\HeroResults\$Tag-shrine-journals.json" -Encoding UTF8
