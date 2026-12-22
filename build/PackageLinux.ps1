#requires -Version 7.3
param(
    [ValidateSet('x64', 'arm64')][string]$Arch = 'x64',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../dist')
)
. "$PSScriptRoot/Desktop.ps1"
$rid = "linux-$Arch"
$debArch = if ($Arch -eq 'x64') { 'amd64' } else { 'arm64' }
$build = "$root/.build/$rid/$([Guid]::NewGuid().ToString('N'))"
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$usr = "$build/usr"
$app = "$usr/lib/HaiDaoChuan"
Publish-Desktop $rid $app
Write-Archive $app "$out/海盗传-$version-$rid.tar.gz"

$control = [IO.Directory]::CreateDirectory("$build/metadata").FullName
$apps = [IO.Directory]::CreateDirectory("$usr/share/applications").FullName
$icons = [IO.Directory]::CreateDirectory("$usr/share/icons/hicolor/256x256/apps").FullName
# 复用桌面图标中的 256 像素 PNG。
$ico = [IO.File]::ReadAllBytes("$root/src/Assets/App.ico")
for ($i = 6; $i -lt 6 + 16 * [BitConverter]::ToUInt16($ico, 4); $i += 16) {
    if ($ico[$i] -ne 0 -or $ico[$i + 1] -ne 0) { continue }
    $start = [BitConverter]::ToInt32($ico, $i + 12)
    $size = [BitConverter]::ToInt32($ico, $i + 8)
    [IO.File]::WriteAllBytes("$icons/haidaochuan.png", [byte[]]$ico[$start..($start + $size - 1)])
    break
}
[IO.File]::WriteAllText("$apps/haidaochuan.desktop", @"
[Desktop Entry]
Type=Application
Name=海盗传
Exec=/usr/lib/HaiDaoChuan/HaiDaoChuan
Icon=haidaochuan
Terminal=false
Categories=Network;FileTransfer;

"@.Replace("`r",""))
[IO.File]::WriteAllText("$control/control", @"
Package: haidaochuan
Version: $version
Architecture: $debArch
Section: net
Priority: optional
Maintainer: Felix.Lee <274953915+kalixlee@users.noreply.github.com>
Depends: libc6, libgcc-s1, libstdc++6, libgl1, libx11-6, libice6, libsm6, libxrandr2, libxi6, libxcursor1, libxext6, libfontconfig1, libfreetype6, libssl3 | libssl3t64, libicu78 | libicu76 | libicu74 | libicu72 | libicu70, zlib1g
Recommends: fonts-noto-cjk, xdg-utils
Description: 海盗传局域网文件传输工具
 支持设备发现、通过 IP 连接、断点续传和文件校验。

"@.Replace("`r",""))
[IO.File]::WriteAllText("$build/debian-binary", "2.0`n")
Write-Archive $control "$build/control.tar.gz" -ContentsOnly
Write-Archive $usr "$build/data.tar.gz"
$package = "$out/海盗传-$version-$debArch.deb"
Push-Location -LiteralPath $build
try {
    if ($IsWindows) { tar.exe --format ar -cf package.deb debian-binary control.tar.gz data.tar.gz }
    else { ar rc package.deb debian-binary control.tar.gz data.tar.gz }
    if ($LASTEXITCODE) { throw '创建 deb 安装包失败。' }
    Copy-Item -LiteralPath 'package.deb' -Destination $package -PassThru
} finally { Pop-Location }
