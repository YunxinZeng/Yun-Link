# 联屏 LinkDesk 1.3.0

在 Windows 统一管理安卓手机、平板、iPhone 和 iPad。原 AndroidDesk 项目继续在这个仓库更新。

[Windows x64 完整包](https://github.com/YunxinZeng/AndroidDesk/releases/download/v1.3.0/LinkDesk-1.3.0-Windows-x64.zip) · [Android APK](https://github.com/YunxinZeng/AndroidDesk/releases/download/v1.3.0/LinkDesk-1.3.0.apk) · [完整源码](https://github.com/YunxinZeng/AndroidDesk/releases/download/v1.3.0/LinkDesk-1.3.0-Source.zip) · [SHA-256](https://github.com/YunxinZeng/AndroidDesk/releases/download/v1.3.0/SHA256SUMS.txt)

## 快速开始

1. 将 Windows 压缩包完整解压到可写目录，打开 **LinkDesk.exe**。安卓设备管理使用已授权的 ADB。普通局域网桌面串流在两端完成可信配对。
2. 在「我的设备」选择安卓设备，点「投屏控制」。要显示机身，在「投屏外观」选择机型和颜色。默认画面铺满内屏，边角由圆角遮挡。选择「边框适配画面」可保留安卓原始比例。
3. 投屏时拖动边框、右键拖动或 Alt 加左键移动窗口。拖机身四角缩放。点击输入框可使用电脑输入法。
4. iPhone 或 iPad 在「添加苹果设备」开启 AirPlay 接收，在手机控制中心选择屏幕镜像。键鼠控制需要独立授权。
5. 「投屏设置 → iPhone / iPad 驱动与键鼠设置」提供 **一键安装投屏驱动** 和 **一键安装键鼠驱动** 两个按钮。投屏不要求开发者模式。键鼠控制需要在 iPhone 或 iPad「设置 → 隐私与安全性 → 开发者模式」开启并重启确认。保持 USB 连接，安装按钮会通过所选设备验证触控和键盘服务。
6. 「DLSS-NR 增强」旁点 **一键安装**。模型和键鼠映像支持加速线路、自动校验和失败续传，无需手动导入。

![主面板](docs/linkdesk130.png)

支持多设备悬浮球、电量查看、文件互传、剪贴板共享、虚拟磁盘挂载和电脑桌面串流。升级前等写回完成并卸载磁盘，保留配对数据和设置。安卓沿用原测试签名以支持覆盖升级，Windows 未做发行签名。

[中文手册](使用说明.md) · [构建说明](BUILD.md) · [第三方组件](THIRD-PARTY-NOTICES.txt) · [历史发布](https://github.com/YunxinZeng/AndroidDesk/releases)
