#requires -Version 7.5
param(
    [switch]$Bridge,
    [string]$Tag,
    [string]$Notes,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../dist')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$public = Join-Path $root 'shared/Updates/release.pub'
$version = ([xml](Get-Content -LiteralPath "$root/src/HaiDaoChuan.csproj" -Raw)).Project.PropertyGroup.Version
if ($Bridge.IsPresent -ne ($version -ceq '1.2.1') -or [version]$version -lt [version]'1.2.1') {
    throw '仅 1.2.1 必须且允许使用 -Bridge 双签。后续版本只用新密钥签名。'
}
. "$PSScriptRoot/SigningKey.ps1"
$rsa = Open-LocalSigner ([IO.File]::ReadAllText($public).Trim())
try {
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
        SignatureV2 = [Convert]::ToBase64String($signature)
    }
    if ($Bridge) {
        $oldKey = [Security.Cryptography.CngKey]::Open('HaiDaoChuan.Updates.v1')
        $oldRsa = [Security.Cryptography.RSACng]::new($oldKey)
        try {
            $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($oldRsa.ExportSubjectPublicKeyInfo()))
            if ($hash -cne 'EDECEEEB4AACED05B17A8D1950FA0B95877D53082BA7F40CB5B0916DC7A75FF7') {
                throw '旧签名身份不属于 1.2.0 客户端。'
            }
            $envelope.Signature = [Convert]::ToBase64String($oldRsa.SignData($bytes,
                [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1))
        } finally {
            $oldRsa.Dispose()
            $oldKey.Dispose()
        }
    }
    $path = Join-Path $OutputDirectory "updates-$version.json"
    Write-NewFile $path ([Text.Encoding]::UTF8.GetBytes(($envelope | ConvertTo-Json -Compress)))
    Get-FileHash -LiteralPath $path
} finally {
    $rsa.Dispose()
}
