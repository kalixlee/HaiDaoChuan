#requires -Version 7.5
using namespace System.Security.Cryptography

# 仅发布机使用。日常签名不依赖 D 盘；迁移用的加密 PKCS#8 不依赖 Windows 账号。
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw '请在 Windows 发布账号下使用。' }
$signerHome = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'HaiDaoChuan.Publisher'
$signerPath = Join-Path $signerHome 'updates-v2.dpapi'

function New-PrivateDirectory([string]$Path) {
    if (Test-Path -LiteralPath $Path) { throw "目标已存在，拒绝覆盖：$Path" }
    $acl = [Security.AccessControl.DirectorySecurity]::new()
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($sid in [Security.Principal.WindowsIdentity]::GetCurrent().User,
        [Security.Principal.SecurityIdentifier]::new('S-1-5-18')) {
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
            $sid, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
    }
    [IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($Path), $acl)
}

function Write-NewFile([string]$Path, [byte[]]$Bytes) {
    $stream = [IO.File]::Open($Path, 'CreateNew', 'Write', 'None')
    try { $stream.Write($Bytes); $stream.Flush($true) } finally { $stream.Dispose() }
}

function Test-SigningKey([RSA]$Key, [string]$Pin) {
    if ($Key.KeySize -ne 3072 -or [Convert]::ToBase64String($Key.ExportSubjectPublicKeyInfo()) -cne $Pin) {
        throw '签名身份与发布公钥不一致。'
    }
    $verifier = [RSA]::Create()
    try {
        $n = 0
        $verifier.ImportSubjectPublicKeyInfo([Convert]::FromBase64String($Pin), [ref]$n)
        $challenge = [RandomNumberGenerator]::GetBytes(48)
        $sig = $Key.SignData($challenge, [HashAlgorithmName]::SHA256, [RSASignaturePadding]::Pkcs1)
        if (!$verifier.VerifyData($challenge, $sig, [HashAlgorithmName]::SHA256, [RSASignaturePadding]::Pkcs1)) {
            throw '签名自检失败。'
        }
    } finally { $verifier.Dispose() }
}

function Save-LocalSigner([RSA]$Key, [string]$Pin) {
    Test-SigningKey $Key $Pin
    if (!(Test-Path -LiteralPath $signerHome)) { New-PrivateDirectory $signerHome }
    if ((Get-Item -LiteralPath $signerHome -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw '签名目录不能是链接。'
    }
    $bytes = $Key.ExportPkcs8PrivateKey()
    try {
        $cipher = [ProtectedData]::Protect($bytes, $null, [DataProtectionScope]::CurrentUser)
        Write-NewFile $signerPath $cipher
    } finally { [Array]::Clear($bytes) }
}

function Open-LocalSigner([string]$Pin) {
    $key = [RSA]::Create()
    try {
        $bytes = [ProtectedData]::Unprotect([IO.File]::ReadAllBytes($signerPath), $null, [DataProtectionScope]::CurrentUser)
        try {
            $n = 0
            $key.ImportPkcs8PrivateKey($bytes, [ref]$n)
            if ($n -ne $bytes.Length) { throw '本机密钥文件异常。' }
        } finally { [Array]::Clear($bytes) }
        Test-SigningKey $key $Pin
        return $key
    } catch { $key.Dispose(); throw }
}

function Open-BackupSigner([string]$Path, [char[]]$Password, [string]$Pin) {
    $key = [RSA]::Create()
    try {
        $n = 0
        $encrypted = [IO.File]::ReadAllBytes($Path)
        $key.ImportEncryptedPkcs8PrivateKey($Password, $encrypted, [ref]$n)
        if ($n -ne $encrypted.Length) { throw '备份长度不正确。' }
        Test-SigningKey $key $Pin
        return $key
    } catch { $key.Dispose(); throw '备份密码不正确、文件损坏或公钥不匹配。' }
}

function Save-BackupSigner([RSA]$Key, [string]$Path, [char[]]$Password, [string]$Pin, [switch]$Replace) {
    if ($Password.Length -lt 16) { throw '备份密码至少需要 16 个字符。' }
    $pbe = [PbeParameters]::new([PbeEncryptionAlgorithm]::Aes256Cbc, [HashAlgorithmName]::SHA256, 650000)
    $tmp = $Path + '.' + [guid]::NewGuid().ToString('N')
    Write-NewFile $tmp ($Key.ExportEncryptedPkcs8PrivateKey($Password, $pbe))
    try {
        # 验证磁盘上的密文能够独立恢复、签名后才发布备份。
        $restored = Open-BackupSigner $tmp $Password $Pin
        $restored.Dispose()
        [IO.File]::Move($tmp, $Path, $Replace.IsPresent)
    } finally { if ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) } }
}
