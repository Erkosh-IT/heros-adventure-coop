param([Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role,
      [Parameter(Mandatory)][string]$Directory,[Parameter(Mandatory)][guid]$Campaign)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Guest observer required'}
$directoryPath=[IO.Path]::GetFullPath($Directory)
if($directoryPath -cnotmatch ('^C:\\HeroResults\\qa-[0-9]{3}-'+$Role+'$')){throw 'Unexpected QA export directory'}
$cfg="C:\HeroDual\$Role\BepInEx\config\local.herosadventure.coop.diagnostics.cfg"
$keys=@(Select-String -LiteralPath $cfg -Pattern '^SessionToken = ([0-9A-Fa-f]{32})$')
if($keys.Count -ne 1){throw 'No unique paired guest configuration'}
$token=$keys[0].Matches[0].Groups[1].Value
$key=New-Object byte[] 16
for($i=0;$i -lt 16;$i++){$key[$i]=[Convert]::ToByte($token.Substring(2*$i,2),16)}
function Mac([byte[]]$secret,[byte[]]$body){
    $mac=New-Object Security.Cryptography.HMACSHA256
    try{$mac.Key=$secret;return ,$mac.ComputeHash($body)}finally{$mac.Dispose()}
}
try{
    $id=$Campaign.ToString('N')
    $file=if($Role -ceq 'Host'){'deposit-ledger.bin'}else{'recipient.bin'}
    $path=Join-Path $directoryPath $file
    $verdict=[ordered]@{Campaign=$id;Role=$Role;File=$file;Exists=(Test-Path -LiteralPath $path -PathType Leaf);Valid=$false;SHA256=$null}
    if($verdict.Exists){
        $data=[IO.File]::ReadAllBytes($path)
        if($data.Length -le 32 -or $data.Length -gt 1024){throw 'Unexpected proof size'}
        if($Role -ceq 'Host'){
            $domain="Hero.coop.stash.deposit.ledger.v2|$id|C:\USERS\HEROHOST"
            $body=[byte[]]$data[0..($data.Length-33)]
            $tag=[byte[]]$data[($data.Length-32)..($data.Length-1)]
        }else{
            $domain="withdraw/recipient/1/$id"
            $body=[byte[]]$data[32..($data.Length-1)]
            $tag=[byte[]]$data[0..31]
        }
        $derived=Mac $key ([Text.Encoding]::UTF8.GetBytes($domain))
        try{$expected=Mac $derived $body}finally{[Array]::Clear($derived,0,$derived.Length)}
        if([BitConverter]::ToString($tag) -cne [BitConverter]::ToString($expected)){throw 'Exported proof MAC mismatch'}
        $verdict.Valid=$true
        $verdict.SHA256=(Get-FileHash -LiteralPath $path).Hash
    }
    $verdict|ConvertTo-Json|Set-Content -LiteralPath "$directoryPath/transfer-integrity.json" -Encoding UTF8
}finally{[Array]::Clear($key,0,$key.Length)}
