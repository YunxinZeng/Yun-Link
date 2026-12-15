# 安卓设备管理面板

Windows 原生 WPF 应用，支持 Android USB 调试、无线配对、多设备选择、截图和 scrcpy 投屏控制。

[下载 Windows 版](https://github.com/YunxinZeng/AndroidDesk/releases/latest) · [观看 Windows 实机使用录屏](https://github.com/YunxinZeng/AndroidDesk/releases/download/v1.1.0/AndroidDesk-Windows-Hands-On.mp4)

设置提供启动时自动检查更新、手动检查和作者说明。发现新版后可前往 GitHub 下载。

## 安装

1. 解压 Windows 发布包。
2. 从 [Android 官方平台工具](https://developer.android.com/tools/releases/platform-tools) 下载 Windows 版，将解压后的平台工具放进程序旁边的 adb 目录，确保 adb/adb.exe 存在。
3. Windows 发布包已包含 scrcpy。
4. 双击「安卓设备管理面板.exe」。USB 首次连接请在设备上允许调试。无线连接可扫码、输入配对码或填写已授权设备的连接地址。

## 作者、许可与更新

作者与维护者为 YunxinZeng。原创源码采用 MIT 许可证，见 LICENSE。

程序使用 [QRCoder](https://github.com/Shane32/QRCoder)，按其 MIT 许可分发，许可证随包提供。Android SDK Platform-Tools 与 scrcpy 由各自上游提供，适用各自条款。

更新与下载见 [GitHub Releases](https://github.com/YunxinZeng/AndroidDesk/releases/latest)。

构建方法见「源码」目录中的 README。开发文件以 Visual Studio Build Tools 和 Windows .NET Framework 为目标。
