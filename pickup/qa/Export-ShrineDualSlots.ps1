param([Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Tag)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or (Get-Process Wulin -ErrorAction SilentlyContinue)){throw 'Stopped isolated shrine clients required'}
. "$PSScriptRoot/SlotFiles.ps1"
$seed=Get-Content "$PSScriptRoot/test-slots/manifest.json" -Raw|ConvertFrom-Json
$out="C:\HeroResults\shrine-slots-$Tag";$partial="$out.partial"
try{
    if((Test-Path $out) -or (Test-Path $partial)){throw 'Existing export'}
    $null=New-Item -ItemType Directory $partial
    $rows=foreach($r in 'Host','Join'){
        $d="C:\HeroDual\$r";$meta=Get-ChildItem "$d/process-*.json"|Sort-Object LastWriteTimeUtc|Select-Object -Last 1
        $p=Get-Content $meta.FullName -Raw|ConvertFrom-Json
        if($p.Profile -cne "C:\Users\Hero$r" -or $p.Account -cne "Hero$r" -or (Get-Content "$d/exit-$($p.Attempt).txt" -Raw) -notmatch '^exit=0 '){throw 'Wrong guest or exit'}
        $start=[DateTimeOffset]::Parse($p.StartedUtc).UtcDateTime
        $src="$($p.Profile)\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"
        $dest=[IO.Directory]::CreateDirectory("$partial/$r/Save0").FullName;$mapChanged=$false
        foreach($f in GetSlotMembers $src){
            $initial=@($seed.Members|Where-Object {$_.Role -ceq $r -and $_.File -ceq $f.Name})
            if($initial.Count -ne 1){throw "Unexpected $r slot member $($f.Name)"}
            $to=Join-Path $dest $f.Name;[IO.File]::Copy($f.FullName,$to,$false)
            $hash=(Get-FileHash $to).Hash;$changed=$hash -cne $initial[0].SHA256
            if((Get-FileHash $f.FullName).Hash -cne $hash -or ($changed -and $f.LastWriteTimeUtc -lt $start)){throw 'Save provenance mismatch'}
            if($f.Name -ceq 'SaveObjectMapManager.save' -and $changed){$mapChanged=$true}
            [pscustomobject]@{Role=$r;PID=$p.PID;File=$f.Name;SHA256=$hash;SeedSHA256=$initial[0].SHA256;Changed=$changed;ModifiedUtc=$f.LastWriteTimeUtc.ToString('o')}
        }
        if(!$mapChanged){throw "$r native map file did not change after the pickup"}
    }
    if(@($rows).Count -ne @($seed.Members).Count){throw 'Partial save export'}
    $rows|ConvertTo-Json -Depth 4|Set-Content "$partial/manifest.json" -Encoding UTF8
    [IO.Directory]::Move($partial,$out)
}catch{$_|Out-String|Set-Content "C:\HeroResults\shrine-slots-$Tag-error.txt";exit 1}
