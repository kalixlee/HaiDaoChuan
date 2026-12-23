#requires -Version 7.3
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$version = ([xml](Get-Content -LiteralPath "$root/cross/Directory.Build.props" -Raw)).Project.PropertyGroup.Version

function Publish-Desktop([string]$Runtime, [string]$Destination) {
    dotnet publish "$root/cross/Desktop/HaiDaoChuan.csproj" -c Release -r $Runtime --self-contained true `
        -p:DebugSymbols=false -p:DebugType=None --nologo -o $Destination
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath "$Destination/HaiDaoChuan")) {
        throw "构建 $Runtime 失败。"
    }
    $config = Get-Content -LiteralPath "$Destination/HaiDaoChuan.runtimeconfig.json" -Raw | ConvertFrom-Json
    if ('Microsoft.NETCore.App' -notin $config.runtimeOptions.includedFrameworks.name) {
        throw "$Runtime 未包含 .NET 运行时。"
    }
    foreach ($lib in 'libcoreclr.so','libhostfxr.so','libSkiaSharp.so','libHarfBuzzSharp.so') {
        if (!(Test-Path -LiteralPath "$Destination/$lib" -PathType Leaf)) { throw "$Runtime 缺少 $lib。" }
    }
}

# 从 Windows 交叉构建时同样写入 Unix 可执行权限。
function Write-Archive([string]$Directory, [string]$Target, [switch]$ContentsOnly) {
    $base = if ($ContentsOnly) { $Directory } else { Split-Path $Directory }
    $null = [IO.Directory]::CreateDirectory((Split-Path $Target))
    $gzip = $tar = $null
    $stream = [IO.File]::Create($Target)
    try {
        $gzip = [IO.Compression.GZipStream]::new($stream, [IO.Compression.CompressionLevel]::Optimal)
        $tar = [System.Formats.Tar.TarWriter]::new($gzip)
        $folders = @(
            if (!$ContentsOnly) { Get-Item -LiteralPath $Directory }
            Get-ChildItem -LiteralPath $Directory -Recurse -Directory -Force
        )
        foreach ($folder in $folders) {
            $name = [IO.Path]::GetRelativePath($base, $folder.FullName).Replace('\', '/') + '/'
            $entry = [System.Formats.Tar.GnuTarEntry]::new([System.Formats.Tar.TarEntryType]::Directory, $name)
            $entry.Mode = [IO.UnixFileMode]493
            $tar.WriteEntry($entry)
        }
        foreach ($file in Get-ChildItem -LiteralPath $Directory -Recurse -File -Force) {
            $name = [IO.Path]::GetRelativePath($base, $file.FullName).Replace('\', '/')
            $entry = [System.Formats.Tar.GnuTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile, $name)
            $entry.Mode = [IO.UnixFileMode]$(if ($file.Name -eq 'HaiDaoChuan' -or $file.Extension -in '.so','.dylib') { 493 } else { 420 })
            $inputFile = $file.OpenRead()
            try {
                $entry.DataStream = $inputFile
                $tar.WriteEntry($entry)
            } finally { $inputFile.Dispose() }
        }
    } finally {
        if ($tar) { $tar.Dispose() }
        if ($gzip) { $gzip.Dispose() }
        $stream.Dispose()
    }
    Get-Item -LiteralPath $Target | Select-Object FullName, Length
}
