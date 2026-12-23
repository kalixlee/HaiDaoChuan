#requires -Version 7.3
param(
    [switch]$Initialize,
    [string]$Tag,
    [string]$Notes,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../dist')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$public = Join-Path $root 'shared/Updates/release.pub'
$name = 'HaiDaoChuan.Updates.v1'
$version = ([xml](Get-Content -LiteralPath "$root/src/HaiDaoChuan.csproj" -Raw)).Project.PropertyGroup.Version
if (!$IsWindows) { throw '请在原 Windows 发布账号下签名。' }
if ($Initialize) {
    if ((Test-Path -LiteralPath $public) -or [Security.Cryptography.CngKey]::Exists($name)) {
        throw '已有签名身份，不允许自动替换。'
    }
    $null = [IO.Directory]::CreateDirectory((Split-Path $public))
    $options = [Security.Cryptography.CngKeyCreationParameters]::new()
    $options.KeyUsage = [Security.Cryptography.CngKeyUsages]::Signing
    $options.ExportPolicy = [Security.Cryptography.CngExportPolicies]::None
    $options.Parameters.Add([Security.Cryptography.CngProperty]::new('Length', [BitConverter]::GetBytes([int]3072), 0))
    $key = [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::Rsa, $name, $options)
} else {
    $key = [Security.Cryptography.CngKey]::Open($name)
}
$rsa = [Security.Cryptography.RSACng]::new($key)
try {
    $pin = [Convert]::ToBase64String($rsa.ExportSubjectPublicKeyInfo())
    if ($Initialize) {
        [IO.File]::WriteAllText($public, $pin)
        Write-Host "已创建本机用户专用签名身份，仅导出公钥：$public"
        return
    }
    if ([IO.File]::ReadAllText($public).Trim() -cne $pin) { throw '本机签名密钥与客户端信任的公钥不一致。' }
    if ($Tag -cnotmatch "^v$([regex]::Escape($version))(-preview\.[1-9][0-9]*)?$" -or
        [string]::IsNullOrWhiteSpace($Notes) -or $Notes.Length -gt 1200) { throw '版本或更新说明有误。' }
    $targets = [ordered]@{
        'win-x64' = @('Windows-x64.msi',"Windows-x64-$version.msi")
        'osx-arm64' = @('macOS-arm64.app.tar.gz',"macOS-Apple-Silicon-arm64-$version.app.tar.gz")
        'osx-x64' = @('macOS-x64.app.tar.gz',"macOS-Intel-x64-$version.app.tar.gz")
        'linux-deb-x64' = @('amd64.deb',"Linux-amd64-$version.deb")
        'linux-x64' = @('linux-x64.tar.gz',"Linux-x64-$version.tar.gz")
        'android' = @('Android.apk',"Android-$version.apk")
    }
    $packages = foreach ($target in $targets.Keys) {
        $item = $targets[$target]
        $file = Get-Item -LiteralPath (Join-Path $OutputDirectory "海盗传-$version-$($item[0])")
        if ($file.Length -lt 1MB -or $file.Length -gt 512MB) { throw "安装包大小异常：$target" }
        [ordered]@{
            Platform = $target
            Name = "HaiDaoChuan-$($item[1])"
            Size = $file.Length
            Sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        }
    }
    $payload = [ordered]@{
        Schema = 1; App = 'io.github.kalixlee.haidaochuan'; Version = $version
        Tag = $Tag; Notes = $Notes; Packages = @($packages)
    } | ConvertTo-Json -Compress -Depth 5
    $bytes = [Text.Encoding]::UTF8.GetBytes($payload)
    $signature = $rsa.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256,
        [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $envelope = [ordered]@{
        Payload = [Convert]::ToBase64String($bytes)
        Signature = [Convert]::ToBase64String($signature)
    } | ConvertTo-Json -Compress
    $path = Join-Path $OutputDirectory "updates-$version.json"
    [IO.File]::WriteAllText($path, $envelope)
    Get-FileHash -LiteralPath $path
} finally {
    $rsa.Dispose()
    $key.Dispose()
}
