# 安卓设备管理面板

此目录与上一层的 exe 共同组成桌面程序。WPF 窗口直接使用 Windows .NET Framework 4.8 和本地 ADB，面板无网页服务器。屏幕查看和控制使用独立的 scrcpy 客户端。

## 构建

在安装了 Roslyn 的 Visual Studio Build Tools 环境中运行 PowerShell 命令。构建正式版前关闭面板。运行时无需 Visual Studio。

    .\Build.ps1
    .\Build.ps1 -Check
    .\Build.ps1 -Preview

正式版将界面与 QRCoder 嵌入单个窗口程序。实际设备工具请与主程序一起保留。Check 生成上层 Check.exe 并执行解析测试和已授权设备探测。Preview 生成上层 Preview.exe，用参数指定本地截图目录。Preview 的可选 live 参数将执行真实截图、断开再连接选中设备，仅在指定测试设备时使用。临时验证程序不随主程序运行。Desk.ico 由 Icon.cs 生成。

## 行为与隐私

- Windows 客户端通过进程参数直接调用指定的 adb.exe 与 scrcpy.exe。无线配对码通过标准输入交给 adb，不写入命令行。二维码随机口令只在配对窗口内短时有效。
- 自动发现只读 ADB 自身的设备列表与 mDNS 服务。自动尝试连接已记住的服务或已授权且网络地址与序列号匹配的 USB 设备。新设备仍受安卓系统授权保护。手动断开会暂停程序的自动重连。没有使用旧式 adb tcpip 5555。
- 多台设备下按硬件序列号归并。不能读取序列号时保留独立通道。终端使用进程级 ANDROID_SERIAL，投屏、截图按目标显式指定。截图只在用户发起时保存。投屏默认不自动同步剪贴板。
- 旧 SDK 的两处 platform-tools 使用 NTFS 目录联接指向 D 盘。保留 SDK 依赖。不要手工清空联接中的文件。旧版启动脚本和版本差异压缩存档放在本目录。系统 PATH 和 Python adbutils 指向 D 盘，独立应用的私有二进制仍由各自应用管理。
- 设置存储在 Screen control miracast\settings.ini。设备记忆含硬件序列号、服务标识、自动连接开关与上一次连接地址。请勿公开这些本机状态、截图或用户的 ADB 密钥。

## 开源实现及参考

- [Android 调试桥与设备授权](https://developer.android.com/tools/adb?hl=zh-cn) 和 [AOSP 无线调试实现说明](https://android.googlesource.com/platform/packages/modules/adb/+/HEAD/docs/dev/adb_wifi.md)。沿用本机 Android SDK Platform-Tools 37.0.3。许可证及声明见 adb\NOTICE.txt。
- [Genymobile scrcpy](https://github.com/Genymobile/scrcpy) 5.0.1 和 [连接选项](https://github.com/Genymobile/scrcpy/blob/master/doc/connection.md)。沿用本机客户端、服务端及依赖，许可证见投屏目录。
- [QRCoder 1.9.0](https://www.nuget.org/packages/QRCoder/1.9.0) 来自 NuGet 官方源，采用 net40 程序集。源码版本为 [9bfb5c8](https://github.com/Shane32/QRCoder/tree/9bfb5c881abce1ea64145ac14195929468c7fbdd)，MIT 许可与包元数据在 wireless control。
- 参考 [android-adb-qr 的配对流程](https://github.com/mkabatek/android-adb-qr/blob/main/adb_pair.py) 识别与随机会话名称对应的配对服务。

## 本机检查

Y700 无极，型号 TB324ZC，Android 16。验证了 USB / 无线同机合并、手动断开恢复、切换无线服务端口、真机截图、无线投屏、通过投屏窗口发送返回操作、USB 直通输入设备枚举、二次启动复用窗口。二维码通过本地解码结构检查。未用第二台实体安卓设备测试首次扫码或配对码授权。未验证 OTG 模式和实体手柄输入。测试时物理数据线仍接着，无线用明确的网络地址验证。
