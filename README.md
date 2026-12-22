# Yun Link

让 Windows、Android、iPhone 和 iPad 协同工作。用电脑键鼠操控手机，在独立窗口运行安卓桌面，或把平板接上大屏，用触控板和虚拟手柄操作应用。支持文件互传、虚拟磁盘、剪贴板共享和电脑串流。

[下载 Windows x64 完整包](https://github.com/YunxinZeng/Yun-Link/releases/download/v1.4.0/Yun-Link-1.4.0-Windows-x64.zip) · [下载 Android APK](https://github.com/YunxinZeng/Yun-Link/releases/download/v1.4.0/Yun-Link-1.4.0.apk) · [1.4.0 更新说明](https://github.com/YunxinZeng/Yun-Link/releases/tag/v1.4.0)

## 在 Windows 打开一个独立的安卓桌面

在安卓设备安装 Yun Link，通过 USB 或无线调试授权电脑。打开 Windows 端，选择设备，点击 **虚拟桌面**。你可以把安卓应用放在不同窗口，最小化到任务栏，或直接拖动边缘改变大小。点击齿轮选择比例、分辨率和 DPI。

![安卓设备页与虚拟桌面入口](docs/yun140-device.png)

## 把平板接上大屏

在安卓端点「启动外接桌面」。从电脑端「安卓桌面」菜单启用外屏控制后，平板可作为触控板、键盘或虚拟手柄。双指滚动和缩放，三指上滑切换任务。多显示器模式可调整屏幕位置。切换主机模式前请接好实体键鼠或手柄。

外屏控制属于 ADB 高级模式。不同设备的外接显示、内屏电源控制、应用多窗口和游戏手柄支持存在差异。关闭虚拟桌面前请保存工作。

## 用电脑操作手机和平板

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

![Yun Link 投屏外观](docs/yun140-apple.png)

**苹果投屏无需开发者模式。** 使用电脑键鼠控制 iPhone 或 iPad 时，单独点「一键安装键鼠驱动」。在设备「设置 → 隐私与安全性 → 开发者模式」开启并重启确认。保持 USB 连接，Yun Link 会核对所选设备的触控和键盘服务。无线键鼠还需完成 Wi-Fi 同步。

需要实验性画面增强时，点击左侧「DLSS-NR 增强」旁的「一键安装」。模型与苹果键鼠组件分别下载，支持换线、校验和断点续传。

## 从旧版本升级

Yun Link 延续 AndroidDesk 和联屏 LinkDesk 的项目历史。升级前等待文件写回，卸载虚拟磁盘并退出旧窗口。保留配对数据和设置。Android 沿用原包名和签名以支持覆盖升级。Windows 主程序未做发行签名。

[使用说明](使用说明.md) · [对应源码与依赖](SOURCES.md) · [SHA-256](https://github.com/YunxinZeng/Yun-Link/releases/download/v1.4.0/SHA256SUMS.txt) · [构建步骤](BUILD.md) · [第三方组件](THIRD-PARTY-NOTICES.txt) · [历史版本](https://github.com/YunxinZeng/Yun-Link/releases)
