$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if (-not (Test-Path '.build\wix\wix.exe')) {
        dotnet tool install wix --version 5.0.2 --tool-path .\.build\wix --allow-roll-forward
        if ($LASTEXITCODE) { throw 'WiX 工具安装失败' }
    }
    $wix = '.\.build\wix\wix.exe'
    if (-not (Test-Path '.wix\extensions\WixToolset.UI.wixext\5.0.2')) {
        & $wix extension add WixToolset.UI.wixext/5.0.2
        if ($LASTEXITCODE) { throw 'WiX 安装界面组件下载失败' }
    }
    if (-not (Test-Path 'src\Assets\App.ico')) { & .\build\AppIcon.ps1 }
    dotnet build .\src\HaiDaoChuan.csproj -c Release --nologo -v:minimal
    if ($LASTEXITCODE) { throw '客户端编译失败' }
    $exe = (Get-Item -LiteralPath 'src\bin\Release\net48\HaiDaoChuan.exe').FullName
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
    $target = "dist\$($info.ProductName)-$($info.ProductVersion).msi"
    & $wix build .\build\Installer.wxs -arch x86 -culture zh-CN -ext WixToolset.UI.wixext/5.0.2 `
        -d "ProductName=$($info.ProductName)" -d "ProductVersion=$($info.ProductVersion)" `
        -d "Author=$($info.CompanyName)" -d "AppExe=$exe" `
        -pdbtype none -intermediatefolder .\.build\package -o $target
    if ($LASTEXITCODE) { throw 'MSI 打包失败' }
    Get-Item -LiteralPath $target | Select-Object FullName, Length
} finally { Pop-Location }
