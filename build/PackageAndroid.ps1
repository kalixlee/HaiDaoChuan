#requires -Version 7.0
param(
    [string]$AndroidSdkDirectory,
    [string]$JavaSdkDirectory,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../dist')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$version = ([xml](Get-Content -LiteralPath "$root/cross/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$project = "$root/cross/Android/HaiDaoChuan.Android.csproj"
# Windows 下 aapt2 对中文中间目录支持不完整。
$build = Join-Path ([IO.Path]::GetTempPath()) "HaiDaoChuan-Android-$($version.Replace('.', ''))"
$options = @()
if ($AndroidSdkDirectory) { $options += "-p:AndroidSdkDirectory=$AndroidSdkDirectory" }
if ($JavaSdkDirectory) { $options += "-p:JavaSdkDirectory=$JavaSdkDirectory" }
dotnet publish $project -c Release --artifacts-path $build @options
if ($LASTEXITCODE) { throw '安卓构建失败。' }
$apk = "$build/publish/HaiDaoChuan.Android/release/io.github.kalixlee.haidaochuan-Signed.apk"
$archive = [IO.Compression.ZipFile]::OpenRead($apk)
try {
    foreach ($abi in 'arm64-v8a','x86_64') {
        foreach ($lib in 'libcoreclr.so','libassembly-store.so','libxamarin-app.so','libSkiaSharp.so') {
            if (!$archive.GetEntry("lib/$abi/$lib").Length) { throw "安装包缺少 $abi/$lib。" }
        }
    }
} finally { $archive.Dispose() }
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
Copy-Item -LiteralPath $apk -Destination "$out/海盗传-$version-Android.apk" -PassThru
