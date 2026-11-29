# Exercise the exact endpoint-selection function with controlled UDP ownership.
# The Sandbox relay itself cannot be started by the host test account.
$ErrorActionPreference='Stop'
$tokens=$null;$errors=$null
$tree=[Management.Automation.Language.Parser]::ParseFile("$PSScriptRoot/Relay-PickupLoss.ps1",[ref]$tokens,[ref]$errors)
if($errors.Count){throw $errors[0]}
$fn=$tree.FindAll({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq 'JoinOwner'},$false)
if($fn.Count -ne 1){throw 'Expected one JoinOwner function'}
. ([scriptblock]::Create($fn[0].Extent.Text))
$owners=@{}
function Owner([int]$port,[string]$role){
    if($role -cne 'Join' -and !($role -ceq 'Host' -and $port -eq 32181)){throw 'Unexpected lookup'}
    return [int]$owners[$port]
}
$a=[Net.IPEndPoint]::new([Net.IPAddress]::Loopback,50501)
$b=[Net.IPEndPoint]::new([Net.IPAddress]::Loopback,50502)
function Check([string]$name,[int]$expected,[int]$actual){
    if($actual -ne $expected){throw "$name expected=$expected actual=$actual"}
    "PASS $name"
}
$owners[$a.Port]=101
Check 'before first Hello, reports cannot bind' 0 (JoinOwner $null 0 $a 3)
Check 'first Hello binds verified owner' 101 (JoinOwner $null 0 $a 1)
Check 'registered endpoint sends ordinary reports' 101 (JoinOwner $a 101 $a 3)
$owners[$b.Port]=102
Check 'concurrent active endpoints cannot replace a live Join' 0 (JoinOwner $a 101 $b 1)
$owners.Remove($a.Port)
Check 'wrong-endpoint report cannot rebind' 0 (JoinOwner $a 101 $b 3)
Check 'restart on a new port with verified owner' 102 (JoinOwner $a 101 $b 1)
$owners[$b.Port]=103
Check 'restart on the same port refreshes owner' 103 (JoinOwner $b 102 $b 1)
$owners.Remove($b.Port)
Check 'unowned Hello rejected even on matching port' 0 (JoinOwner $b 103 $b 1)
$branch=$tree.FindAll({param($n)$n -is [Management.Automation.Language.IfStatementAst] -and
    $n.Clauses[0].Item1.Extent.Text -ceq '$fromHost'},$true)
if($branch.Count -ne 1){throw 'Expected one Host route'}
$route=[scriptblock]::Create(($branch[0].Clauses[0].Item2.Statements|ForEach-Object {$_.Extent.Text}) -join [Environment]::NewLine)
function Emit($ignored){}
function ProbeHost([int]$hostPid,[int]$kind){
    $p=@{Actor=0;Kind=$kind};$peer=$b;$discard=0;$dest=$null
    foreach($trial in 1){. $route;if($dest -eq $b){return $hostPid}}
    return 0
}
$owners[32181]=201
Check 'Host Welcome binds verified owner of port 32181' 201 (ProbeHost 0 2)
Check 'Host snapshot retains active binding' 201 (ProbeHost 201 4)
$owners[32181]=202
Check 'fresh Host Welcome replaces previous PID' 202 (ProbeHost 201 2)
$owners.Remove(32181)
Check 'stale Host Welcome with missing owner is rejected' 0 (ProbeHost 202 2)
