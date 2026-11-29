param([switch]$Forest)
$ErrorActionPreference='Stop'
if($PSScriptRoot -ne 'C:\HeroSmoke' -or $env:USERNAME -ne 'WDAGUtilityAccount'){throw 'Guest only'}
. "$PSScriptRoot\SlotFiles.ps1"
try{
    if(Get-Process Wulin -ErrorAction SilentlyContinue){throw 'Stop both guest test games normally first'}
    $out=if($Forest){'C:\HeroResults\qa-saves-forest'}else{'C:\HeroResults\qa-saves'}
    if(Test-Path $out){throw 'Checkpoint already exists'}
    $work=$out+'.partial'
    [void](New-Item -ItemType Directory $work)
    $rows=foreach($role in 'Host','Join'){
        $game="C:\HeroDual\$role"
        $first=Get-Content "$game\process-1.json" -Raw|ConvertFrom-Json
        $started=[DateTimeOffset]::Parse($first.StartedUtc).UtcDateTime
        if($first.Profile -ne "C:\Users\Hero$role"){throw 'Unexpected profile'}
        $p=Get-ChildItem "$game\process-*.json"|Sort-Object LastWriteTimeUtc|Select-Object -Last 1
        $latest=Get-Content $p.FullName -Raw|ConvertFrom-Json
        if((Get-Content "$game\exit-$($latest.Attempt).txt" -Raw) -notmatch '^exit=0 '){throw 'Missing normal QA exit'}
        $src="$($first.Profile)\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"
        $target=[IO.Directory]::CreateDirectory("$work\$role\Save0").FullName
        foreach($f in GetSlotMembers $src){
            if($f.LastWriteTimeUtc -lt $started){throw 'Save predates this guest test'}
            $hash=(Get-FileHash -LiteralPath $f.FullName).Hash
            $to=Join-Path $target $f.Name
            Copy-Item -LiteralPath $f.FullName -Destination $to
            if((Get-FileHash -LiteralPath $to).Hash -ne $hash){throw 'Checkpoint mismatch'}
            [pscustomobject]@{Role=$role;File=$f.Name;Bytes=$f.Length;SHA256=$hash}
        }
    }
    [pscustomobject]@{Schema=1;Scope='guest-generated TheLastGame QA Save0';SteamDLL='42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431';Utc=[datetime]::UtcNow.ToString('o');Members=$rows}|ConvertTo-Json -Depth 4|Set-Content "$work\manifest.json" -Encoding UTF8
    [IO.Directory]::Move($work,$out)
}catch{$_.Exception.Message|Set-Content 'C:\HeroResults\qa-checkpoint-error.txt';exit 1}
