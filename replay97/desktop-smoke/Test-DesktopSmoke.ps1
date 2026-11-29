$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$parse=$null;$tokens=$null
foreach($p in 'Run-DesktopSmoke.ps1','Observe-Role.ps1'){
    $ast=[Management.Automation.Language.Parser]::ParseFile("$PSScriptRoot/$p",[ref]$tokens,[ref]$parse)
    if($parse.Count){throw $parse[0].Message}
}
$f=$ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq 'Find-Handshake'},$true)
. ([scriptblock]::Create($f.Extent.Text))
$record="$mod/build/thelastgame-dual-93f86d8810/results/054"
$h=Get-Content "$record-Host-LogOutput.log" -Raw
$j=Get-Content "$record-Join-LogOutput.log" -Raw
$hs=Find-Handshake $h '' Host
$js=Find-Handshake $j '' Join
if(!$hs -or $hs.Session -cne $js.Session -or $hs.Campaign -cne $js.Campaign -or $hs.Revision -cne $js.Revision -or $hs.Rows -cne $js.Rows){throw 'Captured role handshakes failed to agree'}
if(Find-Handshake $h $h Host){throw 'Accepted previous session'}
if(Find-Handshake $h '' Join){throw 'Accepted wrong role'}
if(Find-Handshake ($h+"`nWITHDRAW NEGOTIATED role=Host session=$($hs.Session) ready=False") '' Host){throw 'Accepted lost write channel'}
if(Find-Handshake ($h+"`nSTASH VIEW role=Host campaign=$($hs.Campaign) session=$($hs.Session) connected=False revision=unknown rows=unknown fault=lost") '' Host){throw 'Accepted lost stash channel'}
if(Find-Handshake ($j.Replace($js.Session,'0'*32)) '' Join){throw 'Accepted empty session'}
"PASS historical shared-session parser and five negative controls (no game launch)"
