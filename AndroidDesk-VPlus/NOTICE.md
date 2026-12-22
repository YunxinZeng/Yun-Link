# AndroidDesk 安卓端 1.2.2 local5

2026-12-16 至 2026-12-17 本地修改版，基于 qiin2333/moonlight-vplus v12.18.11（94bcac94ae43296cf80c3afc98af22ea224932d0）、Moonlight Android 和各项目贡献者的工作。保留原 README、署名、LICENSE.txt 及 app/src/main/assets/open_source_notices。AndroidDesk 的整合修改采用 GNU GPL v3，按原许可提供且无担保，第三方组件保留各自声明。Java-WebSocket 与 SLF4J 的许可证也位于 assets 内。

本次修改了构建标识、清单、启动器和图标，加入电脑直连、扫码、屏幕与音频播放、输入、游戏库、设备与串流统计、文档树管理和自有的兼容主机界面。DeskCodec 复用 V+ 解码器选择、低延迟参数与偏好读取，DeskHosts 复用主机发现、证书配对、应用列表和 Game 会话。Windows 与主客户端通过局域网消息互通，Windows 不链接 GPL 客户端库。

原项目的 APK 更新器及对应测试保存在 maintenance/upstream-only，仅供维护者合并上游时参考。客户端不请求上游 APK 更新。另改动了 PcView、StreamSettings、Game 性能回调和 NvHTTP 的敏感日志。构建使用非 Root ARM64。不要覆盖 qiin 原有应用。

2026-12-17 增加 DeskDirectOptions、DeskTouch、触控偏好、控制栏与新的双列首页。直连复用 NativeTouchContext.Pointer 与 EnhancedTouchPointerState。DeskRelativeTouchContext 从上游 RelativeTouchContext.kt 生成，仅改构造器传输类型及类名，滚动、拖动与手势判定沿用上游。直连传输协议为 AndroidDesk 自有实现。

## Link 4 · 2026-12-17

继续使用锁定的 qiin2333/moonlight-vplus 94bcac94ae43296cf80c3afc98af22ea224932d0 和其对应 JNI、协议与配置代码。保留原有版权与协议。AndroidDesk 在 apply_client.py 内适配设备发现服务类型、数据库命名、主机日志脱敏、无编码能力拦截、连接过程和失败提示。工作台、配对、参数检查与连接反馈分别见 DeskHome、DeskHosts、DeskConnection。旧 Direct 迁移快照见 docs/host-audit/legacy-direct。新包未发布，完整会话、二级界面替换和依赖核查尚未验收。

## 2026-12-17 · Link 5.2

在已锁定的 V+ 源码中使用 apply_client.py 连接 AndroidDesk 的可信电脑入口、首帧等待、会话操作与错误返回。调试构建按秒汇总 MediaCodec 输出、呈现回调与 AudioTrack 采样计数。保留 V+ 的性能数据、阈值、偏好、触摸判定和诊断动作，默认仪表与详情由 DeskHud.kt、DeskReadings.kt 和 DeskSheet.kt 绘制。PerfHudView.kt 仅保留数据类，PerfHudSheet.kt 保留接口和模型适配。经典模式、其他高级控件及完整可达性仍在审计。

## 2026-12-18 · Link 5.4

AndroidDesk 调整电脑离线提示、操作区和共享授权说明，沿用 V+ 的 ComputerManagerService 轮询、证书与会话入口。未改变上游协议和授权边界。

## 联屏 LinkDesk 1.3 预览版 2 · 2026-12-18

本轮维持 dev.androiddesk.client.parity 和签名。新的显示名为 LinkDesk。DeskHome 新增剪贴板入口及矮横屏排版，DeskClipboard 手动读写文字与图片，DeskClipProvider 仅向已授权的调试 shell 提供临时图像写入入口，其他应用通过系统授予的单张图片 URI 读取。Windows 向安卓桌面串流保留 Foundation 与 Moonlight V+ 集成，不使用早期自研直连。安卓向电脑投屏仍使用 scrcpy。上文 Direct 等条目为历史变更。

## 联屏 LinkDesk 1.3 预览版 3 和 4 · 2026-12-18

DeskHome 的电脑管理说明列出机身、颜色、比例适配和拖动入口。DeskPage、DeskHome、DeskHosts 和 DeskClipboard 在窄横屏按扣除系统边距的宽度排版。外观由 Windows 投屏渲染，安卓端保留原始屏幕与截图。包名、Moonlight V+ 上游协议和配对逻辑保持不变。

## LinkDesk 1.3.0

nonRootRelease 使用现有 dev.androiddesk.client.parity 包名，关闭可调试标志，保持旧安装的升级路径。安卓端不安装电脑驱动。

## Yun Link 1.3.1

产品以 Yun Link 的名称发布。仓库迁移至 https://github.com/YunxinZeng/Yun-Link 。保留原有第三方许可、源码归属、Android 应用标识和配对协议。

## Yun Link 1.3.2 底座测试版

外接窗口使用 Android 开源项目的 [VirtualDisplay](https://github.com/aosp-mirror/platform_frameworks_base/blob/main/core/java/android/hardware/display/VirtualDisplay.java) 和 [Presentation](https://developer.android.com/reference/android/app/Presentation) 公共接口。没有复制 Windows 或联想桌面资源。独立应用只通过系统接口打开。

Linux 容器与小小电脑的使用场景相近。参考 [Tiny Container](https://github.com/Cateners/tiny_container) 的 PRoot 和本地套接字方案，未分发该项目的应用。容器由 [Termux PRoot](https://github.com/termux/proot)、libandroid-shmem、libtalloc 与 [Alpine 3.23 aarch64 软件包](https://gitlab.alpinelinux.org/alpine/aports/-/tree/3.23-stable) 构建。桌面使用 TigerVNC、Fluxbox、XTerm、NEdit 及 X11 工具。全部输入 URL 和摘要在 dock_linux.lock.json 与 APK 的 assets/dock/sources.json。运行版在 Android UID 内使用 PRoot，不提供隔离不受信任代码的边界。

[noVNC 1.6.0](https://github.com/novnc/noVNC/tree/v1.6.0) 的 core、vendor 和声明在 assets/dock/novnc。适配代码为 WebCodecs 检测设置超时，其他源文件沿用上游，原许可和作者声明保留。v86、SeaBIOS 与 Tiny Core 的版本、源码和许可见 assets/dockguest/notices.txt。DroidDeck 不在安装包内，按用户操作从 [GitHub 正式发布页](https://github.com/Droid-Deck/DroidDeck/releases/tag/0.8.0085) 获取标准 APK。

当前仅供本机测试。公开分发前需逐包核查对应源码与许可证，尤其是 Linux 发行版、固件和应用的源代码提供方式，不能以摘要或下载地址代替有义务随附的源码。

## 1.3.2-dock.2 本机增补

Windows 用户态环境采用 [André Zwing 等人的 Hangover 11.16](https://github.com/AndreRH/hangover/releases/tag/hangover-11.16)，包括 Wine 及 FEX 适配，Debian bookworm ARM64 运行库和 Mesa 软件渲染组件。按需输入和 SHA-256 见 product/app/src/main/assets/dock/wine.json，Debian 对应源包见 [Debian Sources](https://sources.debian.org/)。解压使用 org.tukaani:xz:1.9。构建输入和图形增量脚本见 wine-compat/graphics。Linux 环境的 Wine 专用兼容库来自 [DroidDeck 的 noexec.c](https://github.com/Droid-Deck/DroidDeck/blob/1b4c4515f85f1d187e042abd4cd95db62368c654/tools/linuxfs/preload/noexec.c)，GPLv3，单独编译，源码、授权和重建脚本在 wine-compat。未打包完整 DroidDeck 或任何市场 APK。运行库使用独立用户目录，不替换系统驱动。

## Yun Link 1.3.2-dock.8 · 2026-12-22

平板内屏控件由 Yun Link 绘制。DockTrackpad 调用 V+ 的 LocalCursorRenderer 管理位置。DockWinKeyboard 使用 KeyboardRows、KeyboardGeometry、KeyboardPageLayouts 及 KeyboardGestureDetector。DockGamepad 使用 VirtualController.ControllerInputContext、VirtualControllerElement 的 ID、VirtualControllerLayout 和 ControllerPacket，适配自 VirtualControllerConfigurationLoader 的缩放及布局存取、AnalogStick、DigitalPad 和按键合并逻辑。保留 Karim Mreisi 等原作者署名。来源为上述 qiin2333/moonlight-vplus 94bcac94ae43296cf80c3afc98af22ea224932d0，GNU GPL v3。预览状态与真实串流输入独立，未连接系统虚拟手柄。


## Yun Link 1.3.2-dock.9 · 2026-12-22

AndroidDesk-VPlus/dock-bridge 的 DockBridge、DockHid 在用户显式选择的 ADB 高级模式复用 Genymobile/scrcpy v5.0.1 的输入分发、ContentProvider 访问、UHID 设备建立和游戏手柄描述符与报告。版权属 Genymobile、Romain Vimont 及贡献者，Apache License 2.0 见 assets/scrcpy-LICENSE.txt。修改见文件头。DockGamepad 复用上节的 V+ 状态，传给独立的外屏适配层。DockLink 复用 DeskText 的临时剪贴板保护措施。DockTopology 使用系统原生 DisplayTopology。仅本机 Binder，未增加网络端口或使用第三方游戏的内部接口。

## Yun Link 1.3.2-dock.10 · 2026-12-22

本轮在 Yun Link 原生窗口中适配 Android VirtualDisplay。DockAppDisplays、DockBridge 参考并复用 Genymobile/scrcpy v5.0.1 的 NewDisplayCapture、DisplayManager、Controller.injectTouch 和 InputManager。修改和 Apache 2.0 许可见文件头及 assets/scrcpy-LICENSE.txt。Windows 通过同一 scrcpy 的 --new-display 与 --flex-display 调整独立屏幕。DockPadGesture 和 DockTrackpad 复用 Moonlight V+ 94bcac94 的 LocalCursorRenderer、TouchpadScrollScaler、EnhancedTouchPointerState 与 RelativeTouchContext 点击时序，手势输出仅限所选桌面及应用窗口。DockPadSurface 采用 Android 15 的应用内嵌输入接收器，随触控板释放。
