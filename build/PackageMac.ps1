#requires -Version 7.3
param(
    [ValidateSet('arm64', 'x64', 'both')][string]$Arch = 'both',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../dist')
)
. "$PSScriptRoot/Desktop.ps1"

function Write-AppIcon([string]$Path) {
    # .ico 和 .icns 可共用 PNG 数据，后者的块长度采用网络字节序。
    $ico = [IO.File]::ReadAllBytes("$root/src/Assets/App.ico")
    $tags = @{16='icp4';32='icp5';64='icp6';128='ic07';256='ic08'}
    $file = [IO.BinaryWriter]::new([IO.File]::Create($Path))
    try {
        $file.Write([Text.Encoding]::ASCII.GetBytes('icns'))
        $file.Write([int]0)
        for ($i = 6; $i -lt 6 + 16 * [BitConverter]::ToUInt16($ico, 4); $i += 16) {
            $width = if ($ico[$i]) { [int]$ico[$i] } else { 256 }
            if (!$tags.ContainsKey($width)) { continue }
            $offset = [BitConverter]::ToInt32($ico, $i + 12)
            $size = [BitConverter]::ToInt32($ico, $i + 8)
            $file.Write([Text.Encoding]::ASCII.GetBytes($tags[$width]))
            $file.Write([Net.IPAddress]::HostToNetworkOrder([int]($size + 8)))
            $file.Write($ico, $offset, $size)
        }
        $file.BaseStream.Position = 4
        $file.Write([Net.IPAddress]::HostToNetworkOrder([int]$file.BaseStream.Length))
    } finally { $file.Dispose() }
}

$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$targets = if ($Arch -eq 'both') { 'arm64', 'x64' } else { $Arch }
foreach ($cpu in $targets) {
    $rid = "osx-$cpu"
    $app = "$root/.build/$rid/$([Guid]::NewGuid().ToString('N'))/海盗传.app"
    $contents = "$app/Contents"
    Publish-Desktop $rid "$contents/MacOS"
    $null = [IO.Directory]::CreateDirectory("$contents/Resources")
    Write-AppIcon "$contents/Resources/App.icns"
    [IO.File]::WriteAllText("$contents/Info.plist", @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key><string>io.github.kalixlee.haidaochuan</string>
  <key>CFBundleName</key><string>海盗传</string>
  <key>CFBundleDisplayName</key><string>海盗传</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleExecutable</key><string>HaiDaoChuan</string>
  <key>CFBundleIconFile</key><string>App.icns</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSLocalNetworkUsageDescription</key><string>在局域网发现设备并发送或接收文件。</string>
  <key>NSDownloadsFolderUsageDescription</key><string>将确认接收的文件和续传数据保存到下载目录。</string>
  <key>NSHumanReadableCopyright</key><string>著作者：Felix.Lee</string>
</dict>
</plist>
"@)
    if ($IsMacOS) {
        codesign --force --deep --sign - $app
        if ($LASTEXITCODE) { throw '本地临时签名失败。' }
    }
    Write-Archive $app "$out/海盗传-$version-macOS-$cpu.app.tar.gz"
}
