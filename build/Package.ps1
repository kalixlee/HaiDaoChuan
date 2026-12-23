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
    $publish = Join-Path '.build\publish' ([Guid]::NewGuid().ToString('N'))
    dotnet publish .\src\HaiDaoChuan.csproj -c Release -r win-x64 --self-contained true `
        -p:DebugSymbols=false -p:DebugType=None -o $publish --nologo -v:minimal
    if ($LASTEXITCODE) { throw 'Windows 自包含发布失败。' }
    $exe = (Get-Item -LiteralPath "$publish\HaiDaoChuan.exe").FullName
    # 安装包只收录单文件程序。发现外置运行库时禁止生成不完整的 MSI。
    if (Get-ChildItem -LiteralPath $publish -File -Recurse | Where-Object FullName -ne $exe) {
        throw '发现未嵌入的发布文件，请先检查单文件打包配置。'
    }
    $check = Start-Process -FilePath $exe -ArgumentList '--check-runtime' -PassThru -WindowStyle Hidden -Wait
    if ($check.ExitCode -ne 0) { throw "随包运行时或窗口资源加载失败：$($check.ExitCode)" }
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
    $target = "dist\$($info.ProductName)-$($info.ProductVersion)-Windows-x64.msi"
    & $wix build .\build\Installer.wxs -arch x64 -culture zh-CN -ext WixToolset.UI.wixext/5.0.2 `
        -d "ProductName=$($info.ProductName)" -d "ProductVersion=$($info.ProductVersion)" `
        -d "Author=$($info.CompanyName)" -d "AppExe=$exe" `
        -pdbtype none -intermediatefolder .\.build\package -o $target
    if ($LASTEXITCODE) { throw 'MSI 打包失败' }
    Get-Item -LiteralPath $target | Select-Object FullName, Length
} finally { Pop-Location }
