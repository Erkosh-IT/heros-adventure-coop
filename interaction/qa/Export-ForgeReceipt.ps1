param(
    [ValidatePattern('^[0-9]{3}$')][string]$EvidenceId='019',
    [ValidatePattern('^[0-9]{3}$')][string]$JoinScreenshotId
)
$ErrorActionPreference='Stop'
if($PSScriptRoot -ne 'C:\HeroSmoke' -or $env:USERNAME -ne 'WDAGUtilityAccount'){throw 'Offline gameplay guest only'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'External networking enabled'}
$out='C:\HeroResults'
if(!$JoinScreenshotId){$JoinScreenshotId=$EvidenceId}
$manifest=Get-Content 'C:\HeroSmoke\test-slots\manifest.json' -Raw|ConvertFrom-Json
if($manifest.Scope -cne 'guest-generated TheLastGame QA Save0' -or $manifest.SteamDLL -ne '42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431'){throw 'Wrong checkpoint identity'}
$saved=foreach($role in 'Host','Join'){
    $receipt=Get-Content "$out/$EvidenceId-$role-slot-restored.json" -Raw|ConvertFrom-Json
    $slot="C:\Users\Hero$role\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"
    if($receipt.Profile -ne "C:\Users\Hero$role" -or $receipt.Slot -ne $slot -or
        ((Get-Item -LiteralPath $slot).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Unexpected $role manual slot"}
    $expected=@($manifest.Members|Where-Object Role -ceq $role)
    $files=foreach($row in $expected){
        if($row.File -notmatch '^[A-Za-z0-9_.-]+$'){throw 'Unexpected slot member name'}
        $file=Get-Item -LiteralPath (Join-Path $slot $row.File) -ErrorAction SilentlyContinue
        $hash=$null
        if($file -and !($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -and !$file.PSIsContainer){
            $hash=(Get-FileHash -LiteralPath $file.FullName).Hash
        }
        [pscustomobject]@{File=$row.File;Expected=$row.SHA256;Actual=$hash;Matches=($row.SHA256 -ceq $hash)}
    }
    $members=@(Get-ChildItem -LiteralPath $slot -File -Force)
    $hashMatches=$expected.Count -eq $receipt.Files -and $expected.Count -eq $members.Count -and
        !@($files|Where-Object {!$_.Matches}).Count
    [pscustomobject]@{Role=$role;Slot=$slot;RestoredGameSHA256=$receipt.GameHash;ExpectedFiles=$expected.Count;
        ActualFiles=$members.Count;MatchesCheckpoint=$hashMatches;Members=$files}
}
$artifacts=foreach($role in 'Host','Join'){
    foreach($tail in '.png','-LogOutput.log','-unity-1.log','-process-1.json','-slot-restored.json'){
        $id=if($role -eq 'Join' -and $tail -eq '.png'){$JoinScreenshotId}else{$EvidenceId}
        $f=Get-Item -LiteralPath "$out/$id-$role$tail"
        if($f.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected evidence link'}
        [pscustomobject]@{Role=$role;File=$f.Name;Bytes=$f.Length;SHA256=(Get-FileHash -LiteralPath $f.FullName).Hash}
    }
}
[ordered]@{Utc=[DateTime]::UtcNow.ToString('o');EvidenceId=$EvidenceId;Slots=$saved;Files=$artifacts}|
    ConvertTo-Json -Depth 6|Set-Content "$out/forge-evidence-hashes.json" -Encoding UTF8
