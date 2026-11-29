param([Parameter(Mandatory)][string]$Control,[Parameter(Mandatory)][string]$Backup)
$ErrorActionPreference='Stop'
$changes=Get-Content "$PSScriptRoot/controller-updates.json" -Raw|ConvertFrom-Json
foreach($change in $changes){
    $path=Join-Path (Resolve-Path $Control).Path $change.File
    $saved=Join-Path (Resolve-Path $Backup).Path $change.File
    $current=(Get-FileHash -LiteralPath $path).Hash
    if($current -ceq $change.Target){continue}
    if($current -cne $change.Source){throw "Unexpected controller revision $path $current"}
    if(Test-Path -LiteralPath $saved){
        if((Get-FileHash -LiteralPath $saved).Hash -cne $change.Source){throw "Different original already archived in $saved"}
    }else{Copy-Item -LiteralPath $path -Destination $saved}
    $source=[IO.File]::ReadAllText($path)
    $updated=$source.Remove($change.Offset,$change.Remove).Insert($change.Offset,$change.Insert)
    $tokens=$null
    $errors=$null
    [void][Management.Automation.Language.Parser]::ParseInput($updated,[ref]$tokens,[ref]$errors)
    if($errors.Count){throw "Invalid updated controller $path"}
    $temp="$path.$([guid]::NewGuid().ToString('N')).tmp"
    try{
        [IO.File]::WriteAllText($temp,$updated,[Text.UTF8Encoding]::new($change.Bom))
        if((Get-FileHash -LiteralPath $temp).Hash -cne $change.Target){throw "Controller update did not reproduce $($change.Target)"}
        [IO.File]::Replace($temp,$path,[NullString]::Value)
    }finally{if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp}}
}
