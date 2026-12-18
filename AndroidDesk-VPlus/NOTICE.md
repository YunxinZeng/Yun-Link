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
