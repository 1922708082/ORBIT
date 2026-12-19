#requires -Version 7
# 生成每用户、不可导出的 Windows CNG 签名密钥，或使用现存密钥签署稳定更新源。
[CmdletBinding()]
param(
    [switch]$Initialize,
    [string]$File,
    [string]$Output,
    [string[]]$Urls,
    [string]$Notes='',
    [string]$KeyName='ORBIT.Release.Signing.1'
)
$ErrorActionPreference='Stop'
$provider=[System.Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
$pub=Join-Path $PSScriptRoot '..\Native\Update.pub'
if(-not [System.Security.Cryptography.CngKey]::Exists($KeyName,$provider)){
    if(-not $Initialize){throw '当前 Windows 用户缺少发布密钥。'}
    if(Test-Path -LiteralPath $pub){throw '公钥已存在。派生项目请先选择自己的更新源与公钥。'}
    $options=[System.Security.Cryptography.CngKeyCreationParameters]::new()
    $options.Provider=$provider
    $options.KeyUsage=[System.Security.Cryptography.CngKeyUsages]::Signing
    $options.ExportPolicy=[System.Security.Cryptography.CngExportPolicies]::None
    $key=[System.Security.Cryptography.CngKey]::Create([System.Security.Cryptography.CngAlgorithm]::ECDsaP256,$KeyName,$options)
}else{$key=[System.Security.Cryptography.CngKey]::Open($KeyName,$provider)}
$signer=[System.Security.Cryptography.ECDsaCng]::new($key)
try{
    $public=[Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo())
    if($Initialize -and -not (Test-Path -LiteralPath $pub)){
        [IO.File]::WriteAllText($pub,$public)
    }
    if([IO.File]::ReadAllText($pub).Trim() -ne $public){throw '签名密钥与客户端公钥不匹配'}
    if($Initialize){Write-Output '发布公钥已准备就绪。私钥由 Windows 用户密钥库保管。';return}
    $app=Get-Item -LiteralPath $File
    if($app.VersionInfo.ProductVersion -notmatch '^\d+\.\d+\.\d+$'){throw '发布版本应只含三段数字。'}
    if(-not $Urls -or $Urls.Count -gt 3 -or ($Urls|Where-Object { $_ -notmatch '^https://' })){throw '更新源必须包含 1 到 3 个 HTTPS 地址。'}
    $data=[ordered]@{
        product='ORBIT'; platform='win-x64'; version=$app.VersionInfo.ProductVersion
        size=$app.Length;sha256=(Get-FileHash -Algorithm SHA256 -LiteralPath $app.FullName).Hash
        urls=@($Urls);notes=$Notes
    }
    $payload=[Text.Encoding]::UTF8.GetBytes(($data|ConvertTo-Json -Compress -Depth 4))
    $signature=$signer.SignData($payload,[Security.Cryptography.HashAlgorithmName]::SHA256)
    $signed=[ordered]@{payload=[Convert]::ToBase64String($payload);signature=[Convert]::ToBase64String($signature)}
    [IO.File]::WriteAllText($Output,($signed|ConvertTo-Json -Compress))
    Write-Output "签名成功 $($data.version) $($data.sha256)"
}finally{$signer.Dispose();$key.Dispose()}
