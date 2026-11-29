$ErrorActionPreference='Stop'
if($PSScriptRoot -ne 'C:\HeroRegression' -or $env:USERNAME -ne 'WDAGUtilityAccount'){throw 'Disposable Windows Sandbox required'}
$out='C:\HeroResults'
try{
    if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Guest networking is enabled'}
    $env:DOTNET_ROOT="$PSScriptRoot/runtime"
    $env:Path="$env:DOTNET_ROOT;$env:Path"
    $dotnet="$env:DOTNET_ROOT/dotnet.exe"
    $pinned="$PSScriptRoot/release/HerosAdventureCoop.Diagnostics.dll"
    if((Get-FileHash $pinned).Hash -ne '6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20'){throw 'Baseline pin mismatch'}
    function Suite($name,[string[]]$arguments){
        & $dotnet "$PSScriptRoot/apps/$name/$name.dll" @arguments | Set-Content "$out/$name.log" -Encoding UTF8
        if($LASTEXITCODE){throw "$name failed ($LASTEXITCODE)"}
    }
    Suite 'Mock' @()
    Suite 'NetworkTests' @()
    Suite 'SimulatorTests' @($pinned,"$PSScriptRoot/apps/Simulator/Simulator.dll")
    if(Test-Path "$PSScriptRoot/apps/DoorTests/DoorTests.dll"){Suite 'DoorTests' @($pinned)}
    if(Test-Path "$PSScriptRoot/candidate/HerosAdventureCoop.Diagnostics.dll"){
        & $dotnet "$PSScriptRoot/apps/CompiledCandidate/SimulatorTests.dll" "$PSScriptRoot/candidate/HerosAdventureCoop.Diagnostics.dll" "$PSScriptRoot/apps/Simulator/Simulator.dll" |
            Set-Content "$out/CompiledCandidate.log" -Encoding UTF8
        if($LASTEXITCODE){throw 'Compiled 0.9 transport fixture failed'}
    }
    $token=[guid]::NewGuid().ToString('N')
    $mock="$PSScriptRoot/apps/Mock/Mock.dll"
    $server=Start-Process $dotnet -ArgumentList "$mock host 127.0.0.1 32180 $token" -WindowStyle Hidden -RedirectStandardOutput "$out/host.log" -RedirectStandardError "$out/host-errors.log" -PassThru
    try{
        $null=$server.Handle
        $timeout=[Diagnostics.Stopwatch]::StartNew()
        while(!((Get-Content "$out/host.log" -Raw) -match '^READY ')){
            if($server.HasExited -or $timeout.Elapsed.TotalSeconds -gt 10){throw 'Fixture host failed to start'}
            Start-Sleep -Milliseconds 75
        }
        & $dotnet $mock join 127.0.0.1 32180 $token | Set-Content "$out/join.log"
        if($LASTEXITCODE -ne 0 -or !$server.WaitForExit(10000) -or $server.ExitCode -ne 0){throw 'Two-process fixture failed'}
    }finally{if(!$server.HasExited){$server.Kill()};$server.Dispose()}
    $qa="$PSScriptRoot/mod/character/qa"
    & "$qa/Test-CharacterPixels.ps1" -EvidenceDirectory "$out/pixels" | Set-Content "$out/pixels.log"
    $cases=Get-Content "$PSScriptRoot/walks.json" -Raw|ConvertFrom-Json
    if($cases.Count -ne 2){throw 'Expected both receiver references'}
    foreach($case in $cases){
        $parameters=@{}
        foreach($property in $case.Args.PSObject.Properties){$parameters[$property.Name]=$property.Value}
        $result=& "$qa/Measure-Character.ps1" @parameters
        if($result.Status -ne 'PASS'){throw "Recorded $($case.Receiver) gait regression"}
        $result|ConvertTo-Json -Depth 4 | Set-Content "$out/walk-$($case.Receiver).json"
    }
    'PASS'|Set-Content "$out/status.txt"
}catch{$_|Out-String|Set-Content "$out/error.txt";'FAIL'|Set-Content "$out/status.txt"}finally{
    & "$env:windir/system32/shutdown.exe" /s /t 5
}
