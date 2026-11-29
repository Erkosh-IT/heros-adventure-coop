$ErrorActionPreference='Stop'
$test=[IO.Directory]::CreateDirectory("$PSScriptRoot/bin/synthetic").FullName
function Fixture([string]$role,[string]$version,[bool]$wrongFocus=$false){
    $path=Join-Path $test "$role-$version.log"
    $lines=foreach($focus in 'True','False'){
        $offset=if($focus -eq 'False'){1000}else{0}
        foreach($i in 0,1,2){
            $mean=50+$i
            if($version -eq '0.8.0.0'){$mean+=3}
            $first=$offset+120*$i+1
            $last=$first+119
            $res=if($wrongFocus){'800x600'}else{'1518x814'}
            "FRAME CONTROL role=$role plugin=$version map=1400 peer=True frames=120 firstFrame=$first lastFrame=$last local=(5, 5, 0) remote=(6, 5, 0) focused=$focus size=$res meanFrameMs=$mean maxFrameMs=97.2 utc=2026-11-21T19:00:00Z"
        }
    }
    $release=if($version -eq '0.0.0.0'){'0.7.0'}else{'0.8.0'}
    @("Loading [Hero's Adventure Co-op Diagnostics $release]")+$lines|Set-Content -LiteralPath $path
    $path
}
$sampleRoles=@(foreach($role in 'Host','Join'){@{Role=$role;Main="C:\HeroDual\$role\BepInEx\plugins\HerosAdventureCoop.Diagnostics.dll"}})
@{Utc='2026-11-21T18:00:00Z';Mode='Baseline';Target='82D253B086A03CA6ABB79708C4650BB3335B40DC5D61E1B06C708F0AD5976566';SamplerInstalled=$true;Roles=$sampleRoles}|ConvertTo-Json -Depth 3|Set-Content "$test/frame-control-Baseline-synthetic.json"
$argsByRole=@{BaselineHost=Fixture Host '0.0.0.0';BaselineJoin=Fixture Join '0.0.0.0';
    CandidateHost=Fixture Host '0.8.0.0';CandidateJoin=Fixture Join '0.8.0.0'}
$rows=@(& "$PSScriptRoot/Compare.ps1" @argsByRole)
if($rows.Count -ne 4 -or @($rows|Where-Object {$_.Baseline.Frames -ne 360 -or $_.Candidate.MedianWindowMeanMs -ne 54 -or $_.CandidateMinusBaselineMeanMs -ne 3}).Count){throw 'Unexpected synthetic summary'}
'PASS focus groups, 360 matched frames, median and mean differences'
$argsByRole.CandidateJoin=Fixture Join '0.8.0.0' $true
try{& "$PSScriptRoot/Compare.ps1" @argsByRole|Out-Null;throw 'Mismatched resolution accepted'}catch{if($_.Exception.Message -notlike 'UNVERIFIED: Join*'){throw}}
'PASS mismatched resolution rejected'
$argsByRole.CandidateJoin=Fixture Join '0.8.0.0'
$path=$argsByRole.CandidateJoin
@(Get-Content $path|Where-Object {$_ -notmatch 'firstFrame=(121|1121) '})|Set-Content $path
try{& "$PSScriptRoot/Compare.ps1" @argsByRole|Out-Null;throw 'Interrupted windows accepted'}catch{if($_.Exception.Message -notlike 'UNVERIFIED: Join*'){throw}}
'PASS interrupted windows rejected'
$argsByRole.CandidateJoin=Fixture Join '0.8.0.0'
@{Mode='wrong'}|ConvertTo-Json|Set-Content "$test/frame-control-Baseline-synthetic.json"
try{& "$PSScriptRoot/Compare.ps1" @argsByRole|Out-Null;throw 'Accepted unpinned generic assembly version'}catch{if($_.Exception.Message -notlike 'Missing pinned baseline*'){throw}}
'PASS ambiguous CLR version rejected without pinned baseline receipt'
