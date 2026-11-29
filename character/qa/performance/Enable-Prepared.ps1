[CmdletBinding()]
param([Parameter(Mandatory)][string]$RunDirectory)
$ErrorActionPreference='Stop'
$build=(Resolve-Path "$PSScriptRoot/../../../build").Path
$run=(Resolve-Path -LiteralPath $RunDirectory).Path
if((Split-Path $run) -ne $build -or (Split-Path $run -Leaf) -notmatch '^thelastgame-dual-[0-9a-f]{10}$'){throw 'Expected a prepared disposable character run'}
if((Get-ChildItem -LiteralPath "$run/results" -Force) -or (Get-ChildItem -LiteralPath "$run/commands" -Force)){throw 'Run already has commands or results'}
$xml=[xml](Get-Content -LiteralPath "$run/Dual.wsb" -Raw)
$c=$xml.Configuration
if($c.Networking -ne 'Disable' -or $c.ClipboardRedirection -ne 'Disable' -or $c.vGPU -ne 'Disable' -or $c.ProtectedClient -ne 'Enable'){throw 'Sandbox settings differ'}
$mapped=@($c.MappedFolders.MappedFolder|Where-Object SandboxFolder -eq 'C:\HeroSmoke')
if($mapped.Count -ne 1 -or $mapped[0].ReadOnly -ne 'true' -or (Resolve-Path -LiteralPath $mapped[0].HostFolder).Path -ne "$run\control"){throw 'Unexpected guest control mapping'}
$candidate='6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20'
if((Get-FileHash -LiteralPath "$run/release/HerosAdventureCoop.Diagnostics.dll").Hash -ne $candidate){throw 'Candidate pin mismatch'}
$dir="$run/control/performance"
if(Test-Path -LiteralPath $dir){throw 'Performance control already prepared'}
$guest="$run/control/Guest.ps1"
$template=(Resolve-Path "$PSScriptRoot/../Guest.ps1").Path
if((Get-FileHash -LiteralPath $guest).Hash -ne (Get-FileHash -LiteralPath $template).Hash){throw 'Expected unmodified current character guest harness'}
$src=[IO.File]::ReadAllText($guest)
$first='    Start-Service seclogon'
$dispatch="                    'info' {Evidence " + '$role $id' + '}'
foreach($anchor in $first,$dispatch){if([regex]::Matches($src,[regex]::Escape($anchor)).Count -ne 1){throw "Expected one insertion anchor $anchor"}}
$setter="& 'C:\HeroSmoke\performance\Stage-Stopped.ps1' -Mode "
$src=$src.Replace($first,("    "+$setter+'FreshCandidate'+"`r`n"+$first))
$verbs="                    'frame-baseline' { $($setter)Baseline }`r`n                    'frame-candidate' { $($setter)Candidate }`r`n                    'frame-restore' { $($setter)Restore }"
$src=$src.Replace($dispatch,($verbs+"`r`n"+$dispatch))
$tokens=$null;$errors=$null
[void][Management.Automation.Language.Parser]::ParseInput($src,[ref]$tokens,[ref]$errors)
if($errors){throw $errors[0]}
$package=& "$PSScriptRoot/Prepare-Package.ps1"
Copy-Item -LiteralPath $package -Destination $dir -Recurse
Copy-Item -LiteralPath $guest -Destination "$dir/Guest.before.txt"
[IO.File]::WriteAllText($guest,$src,[Text.UTF8Encoding]::new($true))
Write-Output "Prepared $run. No guest launched."
