param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
      [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After,[Parameter(Mandatory)][ValidatePattern('^[a-z0-9-]{1,24}$')][string]$Label)
$ErrorActionPreference='Stop'
$source=(Resolve-Path -LiteralPath $Run).Path;$build=(Resolve-Path "$PSScriptRoot/../../build").Path
$fixture=[IO.Path]::GetFullPath([IO.Path]::Combine($build,'loss-oracle-mutation-'+[guid]::NewGuid().ToString('N')))
if([IO.Path]::GetDirectoryName($fixture) -cne $build -or (Test-Path $fixture)){throw 'Fresh isolated fixture required'}
$check="$PSScriptRoot/Verify-RealLoss.ps1"
$reference=& $check -Run $source -Before $Before -After $After -Label $Label
if(!$reference.FinalTrace){throw 'Sealed successful real evidence required'}
function ExpectFailure($name,$pattern){
    $failure=$null
    try{[void](& $check -Run $fixture -Before $Before -After $After -Label $Label)}catch{$failure=$_.Exception.Message}
    if(!$failure -or $failure -notmatch $pattern){throw "Unexpected oracle outcome for ${name}: $failure"}
    [pscustomobject]@{Mutation=$name;Detected=$true;Reason=$failure}
}
try{
    $tmp=[IO.Directory]::CreateDirectory("$fixture/results").FullName
    [void][IO.Directory]::CreateDirectory("$fixture/control/candidate")
    Copy-Item -LiteralPath "$source/control/CollectibleRelay.ps1" -Destination "$fixture/control"
    foreach($dll in 'HerosAdventureCoop.Diagnostics.dll','HerosAdventureCoop.QA.CollectibleObserver.dll'){
        Copy-Item -LiteralPath "$source/control/candidate/$dll" -Destination "$fixture/control/candidate"
    }
    Copy-Item -LiteralPath "$source/results/candidate-$($reference.CandidateSHA256).json" -Destination $tmp
    foreach($role in 'Host','Join'){foreach($tag in $Before,$After){
        Copy-Item -LiteralPath "$source/results/$tag-$role-LogOutput.log" -Destination $tmp
        Copy-Item -Path "$source/results/$tag-$role-process-*.json" -Destination $tmp
    }}
    $name="collectible-packets-$Label.jsonl";$original=[IO.File]::ReadAllLines("$source/results/$name");$path="$tmp/$name"
    $mutations=@(
        $trimmed=@($original|Where-Object {$_ -notmatch '"Event":"forward-retry","Stage":"commit"'})
        [IO.File]::WriteAllLines($path,$trimmed)
        ExpectFailure 'removed forwarded commit witness' 'eight pickup loss/retry witnesses'
        $edited=@($original|ForEach-Object {if($_ -cmatch '"Event":"stale-claim-sent"'){$_ -creplace '"PacketSHA256":"[A-F0-9]{64}"',('"PacketSHA256":"'+('0'*64)+'"')}else{$_}})
        [IO.File]::WriteAllLines($path,$edited)
        ExpectFailure 'changed replay datagram checksum' 'unchanged host receipt following stale byte replay'
        Copy-Item -LiteralPath "$source/results/$name" -Destination $path -Force
        $join="$tmp/$After-Join-LogOutput.log";$observed=[IO.File]::ReadAllText($join)
        $wrong=[regex]::Replace($observed,'(COLLECTIBLE QA state [^\r\n]*? item=\d+ count=)\d+(?= [^\r\n]*?picked=True)',{param($m)$m.Groups[1].Value+'111'})
        if($wrong -ceq $observed){throw 'Missing observed native award'}
        [IO.File]::WriteAllText($join,$wrong)
        ExpectFailure 'changed native winner inventory count' 'native before-mark|wrong winner/quantity'
    )
    [pscustomobject]@{Result='PASS';SourceTrace=$reference.TraceSHA256;Mutations=$mutations}
}finally{
    if([IO.Path]::GetDirectoryName($fixture) -ceq $build -and [IO.Directory]::Exists($fixture)){
        Remove-Item -LiteralPath $fixture -Recurse -Force
    }
}
