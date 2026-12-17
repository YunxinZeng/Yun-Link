# AndroidDesk · Link 5.7

把 Windows 主屏和系统声音传到 Android，在平板上操作电脑。也可以反向投屏、管理安卓文件，或把指定文件夹挂成 Windows 盘符。

[Windows x64](https://github.com/YunxinZeng/AndroidDesk/releases/download/v1.2.2-link.5.7/AndroidDesk-Link-5.7-Windows-x64.zip) · [Android ARM](https://github.com/YunxinZeng/AndroidDesk/releases/download/v1.2.2-link.5.7/AndroidDesk-1.2.2-link.5.7.apk) · [完整源码包](https://github.com/YunxinZeng/AndroidDesk/releases/download/v1.2.2-link.5.7/AndroidDesk-Link-5.7-Source.zip) · [中文使用说明](使用说明.md) · [构建](BUILD.md) · [校验值](https://github.com/YunxinZeng/AndroidDesk/releases/download/v1.2.2-link.5.7/SHA256SUMS.txt)

![Windows 设备总览，串流和设备管理同时可用](docs/overview.png)

## Link 5.7 无线连接修复

已配对却没上线时，确认手机与电脑连接同一 Wi-Fi，并检查无线调试开关。换网后端口可能改变，使用「无线连接 → 直接连接」填写手机无线调试主页当前的地址和端口。支持中文冒号。

## 第一次连接

1. 在 Windows x64 解压整个 ZIP 到可写目录，运行「安卓设备管理面板.exe」。在 Android 安装 APK。此版本用于测试，Android 包名为 `dev.androiddesk.client.parity`，使用调试签名。若提示签名冲突，请保留原安装和数据。
2. 两端接入同一可信局域网。在电脑点「桌面串流」开启局域网连接，在平板点「连接我的电脑」。首次配对请核对两端显示的配对码。
3. 在 Windows 选中可信设备，点「允许本次共享」。等倒计时出现，在 60 秒内从平板点「连接电脑桌面」。共享会传送主屏与系统声音，并允许鼠标操作。用完在任一端停止，再连时重新授权。

桌面串流使用进程内主机组件，无需另装 Sunshine 或 Moonlight，无需 USB 或无线调试。本次验证环境使用 NVIDIA NVENC。其他显卡、驱动组合及全新系统仍待验证。

## 投屏、文件管理和虚拟盘

这些功能需要 ADB。公开包把可选设备工具分开提供。在 Windows 解压目录阅读并运行 `Install-DeviceTools.cmd`，核对来源和条款后确认。脚本从 [Google](https://developer.android.com/tools/releases/platform-tools) 和 [Genymobile](https://github.com/Genymobile/scrcpy/releases/tag/v5.0.1) 下载并校验 Windows 平台工具 37.0.3 和 scrcpy 5.0.1，不改系统 PATH。下载缓存位于 `%LOCALAPPDATA%\AndroidDesk\ToolCache\5.4`。如果 PowerShell 策略阻止脚本、官方 ZIP 已更新或已有不同版本，可手动配置。

- 将平台工具解压到程序旁的 `adb`，确保有 `adb\adb.exe`。将 scrcpy 解压到同级的 `Screen control miracast`，确保有 `Screen control miracast\scrcpy.exe`、服务端文件及配套 DLL。已有可信工具可以在面板里点「选择设备工具」。
- 授权 USB 或无线调试，重新打开面板。文件管理中进入目标目录后点「挂载为磁盘」，也可用无线磁盘入口。编辑后等写回校验完成，再卸载。详见[断线与缓存恢复](使用说明.md)。

## 验证范围

Link 5.7 是公开测试版。实测 vivo Y77e 与 Y700 无线同时在线。首次配对和完整换网恢复仍待新版复测。以下是 Link 5.4 的串流记录。Y700 无线实测覆盖已有配对、重新授权、两段 AV1 桌面串流、解码显示、音频播放计数、点击、停止与重连，另验证了两种虚拟磁盘入口的读写和卸载。首次会话约 118 秒，3440 × 1440，申请 165 fps，采样显示约 74.7 fps。下图是重连后短时采样，无法代表持续帧率。

![Y700 串流测试画面与 Windows 收到的点击](docs/stream.png)

全量验收尚未通过。长时间稳定性、其他硬件、多指输入及完整上游功能对齐仍待验证。请在可信网络使用，重要文件先备份。Windows 与 APK 均为测试构建。

## 源码与许可

- `源码` 包含 WPF、文件管理、挂载及主机代码。`AndroidDesk-VPlus` 包含 AndroidDesk 的界面、补丁与构建输入清单。完整源码包另含生成的 Gradle 工程、音频触觉 SDK 和 USB/IP 源码依赖。
- 原 AndroidDesk 代码的 [MIT 许可](LICENSE) 保持不变。包含 GPL 组件的组合版本按 GPL v3 提供。参见 [Foundation Sunshine 许可](源码/Native/Host/LICENSE)、[主机署名](源码/Native/Host/NOTICE)、[Android 许可](AndroidDesk-VPlus/LICENSE.txt)、[客户端修改说明](AndroidDesk-VPlus/NOTICE.md)和[第三方声明](THIRD-PARTY-NOTICES.txt)。
- 上游为 [Foundation Sunshine](https://github.com/AlkaidLab/foundation-sunshine/tree/92e8a850158e50b8b78e43c8bb9668b1be7b7a36) 与 [Moonlight V+](https://github.com/qiin2333/moonlight-vplus/tree/94bcac94ae43296cf80c3afc98af22ea224932d0)。感谢各项目贡献者。
