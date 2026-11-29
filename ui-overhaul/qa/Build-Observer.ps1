param()
$ErrorActionPreference='Stop'
$q=$PSScriptRoot;$m=(Resolve-Path "$q/../..").Path
$gen=[IO.Directory]::CreateDirectory("$q/gen").FullName
$src=[IO.File]::ReadAllText("$m/battle103/qa/VictoryDriver.cs")
$i=$src.IndexOf('        var root=GameObject.Find("CoopBattle101.Join");')
$j=$src.IndexOf('        if(name=="Move")joinMoved=true;',$i)
if($i -lt 0 -or $j -lt $i){throw 'Unexpected verified driver'}
$replacement=@'
        if(!PanelProbe.ClickChoice(ticket,nextChoice))return;
        var name=nextChoice.Split(':')[0];
        if(name=="attack" && !alreadyHit)targetHurtBeforeJoin=enemy[6].GetInt32()<enemy[7].GetInt32();
        Record("action",nextChoice);lastTicket=ticket;
        receipts.Add(ticket+" "+nextChoice);
        if(name=="move")joinMoved=true;
'@
$src=$src.Substring(0,$i)+$replacement+$src.Substring($j+'        if(name=="Move")joinMoved=true;'.Length)
[IO.File]::WriteAllText("$gen/VictoryDriver.cs",$src)
$compile=[IO.File]::ReadAllText("$m/battle104/qa/Build-Observer.ps1")
$compile=$compile.Replace('if(single)return;VictoryDriver.Tick();if(external)','if(single)return;PanelProbe.TickResolution();VictoryDriver.Tick();if(external)')
$compile=$compile.Replace('$mod=(Resolve-Path "$PSScriptRoot/../..").Path',('$mod='''+$m+''''))
$compile=$compile.Replace('$PSScriptRoot/SkillFixture.cs',"$m/battle104/qa/SkillFixture.cs").Replace('$mod/battle101/qa/PanelProbe.cs',"$q/PanelProbe.cs").Replace('$mod/battle103/qa/VictoryDriver.cs',"$gen/VictoryDriver.cs")
$compile=$compile.Replace('"$PSScriptRoot/gen"',('"'+$gen+'"')).Replace('"$PSScriptRoot/bin"',('"'+$q+'/bin"'))
[IO.File]::WriteAllText("$gen/BuildUiObserver.ps1",$compile)
& "$gen/BuildUiObserver.ps1"
