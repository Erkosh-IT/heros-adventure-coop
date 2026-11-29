function Get-LocalUnityConfig([string]$text){
    $sections=[regex]::Matches($text,'(?ms)^(?:\uFEFF)?[ \t]*\[IL2CPP\][ \t]*\r?\n.*?(?=^[ \t]*\[|\z)')
    if($sections.Count -ne 1){throw 'Expected one IL2CPP section'}
    $setting=[regex]::Matches($sections[0].Value,'(?m)^[ \t]*UnityBaseLibrariesSource[ \t]*=[ \t]*(?<value>[^\r\n]*?)[ \t]*\r?$')
    if($setting.Count -ne 1){throw 'Missing or repeated UnityBaseLibrariesSource'}
    $value=$setting[0].Groups['value']
    if($value.Value -ceq ''){return $text}
    if($value.Value -cne '2020.3.13.zip'){throw 'Unexpected UnityBaseLibrariesSource value'}
    return $text.Remove($sections[0].Index+$value.Index,$value.Length)
}
function Get-ConfigBytes($path){
    # Decode strict UTF-8 including any BOM, preserve all bytes outside the configured value.
    $utf8=[Text.UTF8Encoding]::new($false,$true)
    $original=$utf8.GetString([IO.File]::ReadAllBytes($path))
    return ,$utf8.GetBytes((Get-LocalUnityConfig $original))
}
function Get-BytesHash([byte[]]$bytes){
    $sha=[Security.Cryptography.SHA256]::Create()
    try{return [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','')}finally{$sha.Dispose()}
}
