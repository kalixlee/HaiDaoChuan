# 海盗传 · Linux

版本：1.2.1（跨平台试用版） · 著作者：Felix.Lee

Linux 版与 Windows、macOS、Android 使用同一传输协议。[其他平台下载和互传说明](https://github.com/kalixlee/HaiDaoChuan/tree/main)。

## 安装

两个 x64 包都自带 .NET 10 和界面运行库，无需另装 .NET 或开发工具，任选其一即可。

- **推荐**：在 Debian、Ubuntu 桌面系统上，用软件中心打开 [DEB 安装包](https://github.com/kalixlee/HaiDaoChuan/releases/download/v1.2.1-preview.1/HaiDaoChuan-Linux-amd64-1.2.1.deb) 并安装。系统库由软件中心自动处理，可能需要联网。安装后从应用菜单启动“海盗传”。
- [解压版](https://github.com/kalixlee/HaiDaoChuan/releases/download/v1.2.1-preview.1/HaiDaoChuan-Linux-x64-1.2.1.tar.gz) 仅适合已有 X11 或 XWayland、OpenGL、Fontconfig、中文字体、ICU、OpenSSL 3 和 `xdg-open` 的 glibc 桌面。完整解压后打开文件夹中的 `HaiDaoChuan`。

## 软件更新

1.2.0 用户可点顶部云下载图标，选择“检查更新”安装 1.2.1 双签过渡版，重启后再检查后续更新。1.1.1 及更早版本须手动安装。

更新同时检查 GitHub 和局域网，优先取同伴缓存，独立验证签名和文件。等待收发和排队结束后，DEB 交给系统软件安装器确认；解压版打开新版压缩包，请完整解压到新目录后启动。也可为其他平台选择“缓存安装包”。[共享与更新说明](https://github.com/kalixlee/HaiDaoChuan/tree/main#软件更新)。

## 收发文件

1. 左侧显示本机计算机名、可用 IPv4 地址和在线设备。选中目标电脑，核对名称和 IP；也可以用“通过 IP 连接”输入对方显示的局域网地址。
2. 点击中间的文件区选择文件，或直接拖入文件。多选时按队列逐个发送。点击“发送”后，接收方逐个核对并确认。
3. 默认保存到 `~/Downloads/海盗传`。底部文件夹设置按钮可更改位置。已有同名文件会保留，新文件加序号。清除已完成记录不会删除文件。

## 断点续传

传输中可以暂停。断网、暂停或关闭软件后，保留发送端的原文件和接收端原目录下的 `.linchuan-*.part` 文件。两边重新打开海盗传，发送方在记录中点三角形的“继续发送”，接收方确认“继续接收”。若发送记录已移除，重新发送原文件也会查找断点。

续传以接收端实际保存的字节数为准。完整文件通过 SHA-256 校验后才会改为正式文件名。断点已损坏时会提示校验失败，清除不完整内容后需重新发送。已更改的源文件需作为新文件添加。

## 连接问题

- 自动发现使用 UDP `42861`，手动连接和传输使用 TCP `42861`。仅在可信局域网中允许连接，程序不会主动修改防火墙。
- 设备搜不到时，可刷新列表或直接输入对方的 IPv4。若直连也失败，检查对方软件是否已打开、端口是否可用、无线接入点是否隔离了终端。
- 文件走 TLS 加密连接，发送时会核对目标设备的证书指纹。初次发现和对方报告的计算机名不是经过认证的身份，请只接收可信来源的文件。两端均须运行海盗传，不与其他传输工具互通。

## 开发者构建

`linux` 分支使用 C#、.NET 10 和 Avalonia。桌面入口位于 `cross/Desktop`，界面与传输核心位于 `cross/Client` 和 `cross/Core`。

安装 .NET 10 或更高版本的 SDK、PowerShell 7.3 或更高版本。Linux 打包还需 `binutils` 中的 `ar`，Windows 使用系统的 `tar.exe`。根目录执行 `pwsh -File ./build/PackageLinux.ps1`，产物位于 `dist/`。可加 `-Arch arm64` 交叉构建 ARM64 版本。Lucide 图标许可见 `src/Assets/LICENSE`。
