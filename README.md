# Yun Link

在 Windows 上连接 Android、iPhone 和 iPad，轻松投屏、用键鼠操控设备、传文件和共享剪贴板。

[下载 Windows x64 完整包](https://github.com/YunxinZeng/Yun-Link/releases/download/v1.3.1/Yun-Link-1.3.1-Windows-x64.zip) · [下载 Android APK](https://github.com/YunxinZeng/Yun-Link/releases/download/v1.3.1/Yun-Link-1.3.1.apk) · [1.3.1 发布说明](https://github.com/YunxinZeng/Yun-Link/releases/tag/v1.3.1)

![Yun Link 设备总览](docs/yun-link-131.png)

## 连接第一台设备

将 Windows 压缩包**完整解压到可写目录**，双击 **Yun Link.exe**。在左栏「我的设备」选择要操作的手机或平板。

| 想做什么 | 从哪里开始 |
| --- | --- |
| 安卓手机或平板投到电脑 | 用 USB 或无线调试授权电脑，选择「投屏控制」。点击输入框后可用电脑输入法打字 |
| iPhone 或 iPad 无线投屏 | 在「添加苹果设备」开启 AirPlay 接收，再从设备控制中心的「屏幕镜像」选择对应的 Yun Link 名称 |
| iPhone 或 iPad 有线投屏 | 用数据线连接并信任电脑，在「投屏设置 → iPhone / iPad 驱动与键鼠设置」点「一键安装投屏驱动」 |
| 传文件和共享剪贴板 | 在设备页打开「发送文件」或「悬浮球与剪贴板」。不同设备可各放一个桌面悬浮球 |
| 从安卓设备操作电脑 | 电脑开启「桌面串流」，安卓安装 Yun Link，点「连接我的电脑」并完成可信配对。此方向不要求开启 ADB |

## 调整投屏

在「投屏外观」选机型和颜色。安卓投屏默认让画面铺满机身，圆角遮住边角。想保留安卓原始比例时，选择「边框适配画面」。拖机身边框、按住右键或 Alt 加左键可移动安卓投屏窗口，拖四角可缩放。

![Yun Link 投屏外观](docs/yun-link-131-frame.png)

**苹果投屏无需开发者模式。** 使用电脑键鼠控制 iPhone 或 iPad 时，单独点「一键安装键鼠驱动」。在设备「设置 → 隐私与安全性 → 开发者模式」开启并重启确认。保持 USB 连接，Yun Link 会核对所选设备的触控和键盘服务。无线键鼠还需完成 Wi-Fi 同步。

需要实验性画面增强时，点击左侧「DLSS-NR 增强」旁的「一键安装」。模型与苹果键鼠组件分别下载，支持换线、校验和断点续传。

## 从旧版本升级

Yun Link 延续 AndroidDesk 和联屏 LinkDesk 的项目历史。升级前等待文件写回，卸载虚拟磁盘并退出旧窗口。保留配对数据和设置。Android 沿用原包名和签名以支持覆盖升级。Windows 主程序未做发行签名。

[使用说明](使用说明.md) · [完整源码](https://github.com/YunxinZeng/Yun-Link/releases/download/v1.3.1/Yun-Link-1.3.1-Source.zip) · [SHA-256](https://github.com/YunxinZeng/Yun-Link/releases/download/v1.3.1/SHA256SUMS.txt) · [构建步骤](BUILD.md) · [第三方组件](THIRD-PARTY-NOTICES.txt) · [历史版本](https://github.com/YunxinZeng/Yun-Link/releases)
