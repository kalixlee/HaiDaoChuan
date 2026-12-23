# 海盗传

版本：1.2.1（跨平台试用版） · 著作者：Felix.Lee

海盗传用于同一可信局域网内的文件互传。Windows、macOS、Linux 和 Android 共用传输协议，支持显示设备名和 IP、自动发现、手动连接、断点续传和文件校验。

## 下载和安装

**使用 1.2.0 的用户**：点版本号旁的云下载图标，选择“检查更新”，按提示升级到 1.2.1。此版本同时由新旧更新密钥签名，用于切换至新的更新公钥。无需卸载、清空数据或安装证书。以后即使有更高版本，1.2.0 也请先升级至 1.2.1，重启应用后再检查更新。

**首次安装或使用 1.1.1 及更早版本的用户**：旧版没有内置更新，请等收发结束后手动安装。每台设备只下载对应的一份文件。各端已自带应用运行时，不用另外安装 .NET、Java 或开发工具，也不用下载源代码。

| 设备 | 直接下载 | 安装方法 |
| --- | --- | --- |
| Windows 10 / 11，64 位 x64 | [Windows 安装包（MSI）](https://github.com/kalixlee/HaiDaoChuan/releases/download/v1.2.1-preview.1/HaiDaoChuan-Windows-x64-1.2.1.msi) | 退出旧版，双击安装，打开桌面上的“海盗传” |
| Mac，Apple 芯片（M 系列） | [Mac 版（Apple 芯片）](https://github.com/kalixlee/HaiDaoChuan/releases/download/v1.2.1-preview.1/HaiDaoChuan-macOS-Apple-Silicon-arm64-1.2.1.app.tar.gz) | 双击解压，将“海盗传.app”拖到“应用程序” |
| Mac，Intel 处理器 | [Mac 版（Intel）](https://github.com/kalixlee/HaiDaoChuan/releases/download/v1.2.1-preview.1/HaiDaoChuan-macOS-Intel-x64-1.2.1.app.tar.gz) | 同上。可在“关于本机”查看芯片或处理器 |
| Ubuntu / Debian 桌面，x64 | [Linux 安装包（DEB，推荐）](https://github.com/kalixlee/HaiDaoChuan/releases/download/v1.2.1-preview.1/HaiDaoChuan-Linux-amd64-1.2.1.deb) | 用系统软件中心打开并安装，从应用菜单启动 |
| 其他兼容的 Linux 桌面，x64 | [Linux 解压版](https://github.com/kalixlee/HaiDaoChuan/releases/download/v1.2.1-preview.1/HaiDaoChuan-Linux-x64-1.2.1.tar.gz) | 完整解压，打开文件夹内的 `HaiDaoChuan` |
| Android 8.0 及以上，ARM64 或 x86_64 | [安卓安装包（APK）](https://github.com/kalixlee/HaiDaoChuan/releases/download/v1.2.1-preview.1/HaiDaoChuan-Android-1.2.1.apk) | 在设备上打开安装包，按提示安装并允许局域网访问 |

[全部下载文件](https://github.com/kalixlee/HaiDaoChuan/releases/tag/v1.2.1-preview.1) · [SHA-256 校验清单](https://github.com/kalixlee/HaiDaoChuan/releases/download/v1.2.1-preview.1/SHA256SUMS.txt) · [双签名更新清单](https://github.com/kalixlee/HaiDaoChuan/releases/download/v1.2.1-preview.1/updates.json)

- **Windows 升级**：新版自带 .NET 10 和 WPF，不再检查 .NET Framework 4.8。用原 Windows 账号安装即可沿用设备身份、接收目录和传输记录。
- **Linux**：推荐用 DEB，所需系统库由软件中心自动处理，可能要联网。解压版仅适合已具备常用图形和系统库的 [兼容桌面](https://github.com/kalixlee/HaiDaoChuan/tree/linux#安装)，不适用于精简或无桌面系统。
- **试用说明**：Mac 版未使用 Apple 开发者证书签名、未公证，系统可能阻止打开。安卓版沿用上版调试证书签名。请先用非敏感文件试传并保留原件。

## 软件更新

点版本号旁的云下载图标进入“软件更新”。启动后会自动检查一次，运行期间每 6 小时复查，也可点“检查更新”。自动检查只取版本信息，确认后才下载。软件会根据本机系统、处理器和安装方式选择对应的包。

**更新本机**：下载优先使用已验证的本地缓存或局域网副本，取不到再访问 GitHub。可关闭面板继续工作。正在发送、排队、接收、等待确认、校验或共享文件时不会启动安装器。待发区还有文件时请先发送或移除。等待期间可重新打开更新面板点“取消”。

| 系统 | 空闲后如何完成升级 |
| --- | --- |
| Windows | 打开 MSI 安装向导，完成更新后重新启动海盗传 |
| macOS | 调用解压工具并在访达中定位压缩包，将解压出的应用拖入“应用程序”替换旧版 |
| Linux | DEB 交给系统软件安装器确认；解压版打开新版压缩包，请完整解压到新目录后启动 |
| Android | 在系统安装器中确认。如果系统要求安装权限，授权后回到海盗传再次点安装 |

**为同事共享更新**：在能上网的设备上检查更新，选择目标平台并点“缓存安装包”。例如 Windows 用户可为 Mac 同事选“Mac · Apple 芯片”。保持海盗传打开和“在局域网共享已验证的更新包”开启。对方发现这台设备后点“检查更新”，即使不能访问 GitHub 也可以从它下载。不同系统或架构的包需要分别缓存，缓存操作本身不会启动安装。

共享默认开启，可随时关闭。只共享本应用已验证的更新包和签名清单，不共享个人文件或接收目录。两种来源均使用内置公钥验证清单签名并核对安装包大小和 SHA-256；签名或内容不符时不会安装。更新清单签名不代替操作系统的开发者签名或公证。

## 第一次互传

1. 两台设备连入同一局域网，打开海盗传。例如 Windows 发给 Mac，先在 Windows 上选中对方的设备名并核对 IP。列表里没有对方时，点“通过 IP 连接”，输入对方显示的 IPv4 地址。
2. 选择文件或在电脑上拖入文件，点“发送”。接收方核对来源和文件名后确认。反向发送时交换操作即可。
3. 电脑默认保存在当前用户的“下载”目录下的“海盗传”文件夹，可更改接收目录。重名文件会加序号，不覆盖原件。
4. 安卓传输时请保持应用在前台。收到文件后，点记录旁的下载图标另存到公共目录。卸载或清除应用数据前请先导出文件。

## 断点续传

传输中可以暂停。断网、暂停或关闭软件后，保留发送端的原文件和接收端原目录下的 `.linchuan-*.part` 文件。两边重新打开海盗传，发送方在记录中点三角形的“继续发送”，接收方确认“继续接收”。若发送记录已移除，重新发送原文件也会查找断点。

续传以接收端实际保存的字节数为准。完整文件通过 SHA-256 校验后才会改为正式文件名。断点已损坏时会提示校验失败，清除不完整内容后需重新发送。已更改的源文件需作为新文件添加。

## 连接问题

- 自动发现使用 UDP `42861`，手动连接和传输使用 TCP `42861`。若 Windows 防火墙提示，只在可信的专用网络中允许海盗传。程序不会主动修改防火墙。
- 设备搜不到时，可刷新列表或直接输入对方的 IPv4。若直连也失败，检查对方软件是否已打开、端口是否可用、无线接入点是否隔离了终端。
- 文件走 TLS 加密连接，发送时会核对目标设备的证书指纹。初次发现和对方报告的计算机名不是经过认证的身份，请只接收可信来源的文件。两端均须运行海盗传，不与其他传输工具互通。

## 验证范围

已在 Windows 本机检查 MSI 自包含启动、四端传输组件 12 个方向的双进程续传及损坏检测。四端的 1.2.0 和 1.2.1 组件均验证通过双签清单。旧版更新器通过本机 TLS 回环从新版共享端离线下载并校验六个包，覆盖缓存损坏、取消等待及传输结束后才交接安装。Windows 升级标识、Android 包名和安装证书与上版一致。未完成四种系统真机之间的联测或逐端实际覆盖安装。

<details>
<summary>开发者：源码分支与构建方法</summary>

普通用户只需上面的安装包。各平台源码和构建说明：[Windows](https://github.com/kalixlee/HaiDaoChuan/tree/main)、[macOS](https://github.com/kalixlee/HaiDaoChuan/tree/macos)、[Linux](https://github.com/kalixlee/HaiDaoChuan/tree/linux)、[Android](https://github.com/kalixlee/HaiDaoChuan/tree/android)。

Windows 分支使用 C#、WPF 和 .NET 10。构建机需要支持 .NET 10 的 SDK 和 PowerShell 7。首次打包需联网获取 WiX 5.0.2 和界面扩展。在仓库根目录执行：

```powershell
pwsh -File .\build\Package.ps1
```

脚本发布 `win-x64` 自包含单文件，检查运行时和窗口资源后生成 `dist\海盗传-1.2.1-Windows-x64.msi`。客户端内嵌 Lucide 图标字体，许可见 `src\Assets\LICENSE`。

### 更新签名与后续发布

1. **保留过渡入口**：`main` 根目录的 `updates.json` 固定指向 1.2.1，须永久保留这个版本的发布附件。只有 1.2.1 使用 `-Bridge`，对相同的 `Payload` 生成 `Signature` 和 `SignatureV2`。1.2.0 验证前者，1.2.1 起只验证后者，不能回退到旧公钥。
2. **恢复发布身份**：新 Windows 账号使用 PowerShell 7.5 或更高版本，运行 `pwsh -STA -File ./build/Manage-Backup.ps1 -Action Verify -Folder '备份目录'`，在本机输入密码。将 `Verify` 改为 `Restore` 可恢复签名，已有密钥不会被覆盖。恢复后用当前账号保护本机签名副本。更新密钥与 Android 应用签名证书是两种不同的身份。
3. **签发下一版**：保持四个分支的 `shared/Updates/` 与内嵌公钥一致。增加三段式版本号及安卓版本码，不要重用同一版本。将六个构建产物放进主分支 `dist`，运行 `pwsh -File ./build/Sign-Updates.ps1 -Tag v1.2.2-preview.1 -Notes '本次更新说明'`（替换为实际版本）。后续版本只需要新密钥。
4. **启用新版本**：按清单 `Packages.Name` 命名，把六个包、签名清单 `updates.json` 及 SHA-256 校验清单上传至对应 GitHub Release。核对下载后只将 `dist/updates-版本号.json` 提交到 `main` 根目录的 `updates-v2.json`，不要覆盖旧入口。私钥、备份及密码均不得提交。

</details>
