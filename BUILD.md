# Yun Link 1.4.0

沿用下方 1.3.1 的开发依赖。先在 AndroidDesk-VPlus 通过 integrate.py 从已锁定上游生成完整工程，它会调用 dockguest_assets.py 和 dock_linux.py。需 Python 3.11+ 和可读 deb 的 bsdtar（Windows 自带 tar.exe），首次联网获取依赖。已有生成树可分别运行下列命令，指定独立目录保存校验通过的 Linux 构建缓存。保留原有产品源码及同步好的清单。普通应用安装与 Linux 运行不需要开启调试。

~~~powershell
py -3 -B AndroidDesk-VPlus/dockguest_assets.py W:/app/src/main/assets/dockguest
py -3 -B AndroidDesk-VPlus/dock_linux.py W:/app/src/main --cache T:/dockcache
gradle.bat -p W:/ :app:assembleNonRootRelease -PaudioHapticsSdkDir=S:/sdk --offline
gradle.bat -p W:/ :app:testNonRootDebugUnitTest -PaudioHapticsSdkDir=S:/sdk --offline
.\tools\verify-apk.ps1 -Tree W:/ -PreviousApk $previous -Release
~~~

Android 应用标识为 dev.androiddesk.client.parity。正式构建采用非调试配置。下方说明列出了签名环境变量，第三方自行编译须用自己的签名。Windows 的 -DockApk 只接受本项目发行证书和当前版本。自行维护的分支应改用自己的证书摘要并重新生成配套 APK 哈希。切勿提交密钥。

## Windows 完整版

使用独立空目录。保留完整源码构建入口 BuildLinkDesk.ps1，传入配套的 -DockApk、-AppleRoot、-OptiRoot 和 -PublicPackage 即可生成公开重绘机身。仅在本机离线整合时，也可以使用下面的构建方式。$runtime 是本机已保存的 Yun-Link-1.3.2-dock.3-beta-Windows-x64-Full.zip，脚本按 SHA-256 锁定整个归档。只复用 Apple、增强投屏组件、入口脚本和相应许可。主程序、原生监听库、ADB、scrcpy、输入服务和 APK 均取自本次构建及指定的设备工具目录。

~~~powershell
.\源码\Build.ps1 -OutputDir $out -DeviceToolsRoot $env:DEVICE_TOOLS -DockApk $apk -DockRuntimeZip $runtime
py -3 -B -X utf8 tools/stage_dock_runtime.py $runtime $out --verify
~~~

只要指定 -DockApk 构建完整面板，就会检查 Apple 核心、无线宿主、USB 工具、机身清单和投屏组件。单独开发用的 -Check、-LinkCheck 或局域网构建不作为交付包。不要把已运行的个人目录放进安装包。打包时排除中间文件、verified-dock.sha256、开发者映像、模型、配对和偏好记录。

实测用另一份独立目录。tools/test_dock_airplay.ps1 -Desktop $test 会在可信网络启动真实接收，检查 UI、监听端口，点击停止并确认端口释放。在测试目录编译带 -DockRuntimeZip 的 -LinkCheck，配好 ADB 和 scrcpy，先把该目录内的 Apple\Frames 改名为 Frames.pending，再运行 LinkCheck.exe $shots frame-recovery。测试用机型和偏好模拟缺包，恢复目录后检查同一面板、颜色和边框。LinkCheck.exe $shots desktop-airplay $transport 仅在没有其他接收器、测试设备已授权时执行。

# Yun Link 1.3.1 正式版构建

GitHub 的 Source.zip 另含 client、audio-haptics 和 archives。Windows 公开包使用下列命令，从锁定的目录尺寸绘制机身。构建输入为开发者准备的设备工具、Mirract 1.8.5 和 Skynizz 1.3.0。安装者只需打开 Yun Link。打包排除 listener-obj、nr-obj、所有运行记录和测试程序，保留完整许可证和中文手册。

~~~powershell
py -3 -B -X utf8 tools/get_link_inputs.py T:\ --ios --client
.\源码\BuildLinkDesk.ps1 -Work T:\ -OutputDir 'T:\release' -DeviceToolsRoot $env:DEVICE_TOOLS -AppleRoot $env:APPLE_ROOT -OptiRoot $env:OPTI_ROOT -PublicPackage
~~~

Android 使用 :app:assembleNonRootRelease。签名从 KEYSTORE_PATH、KEYSTORE_PASSWORD、KEY_ALIAS、KEY_PASSWORD 环境变量读取。自行构建时使用自己的密钥，不要覆盖签名不同的安装。调试和正式构建使用相同的应用标识。下方调试步骤用于开发测试。

以下步骤在原 WPF 和 AndroidDesk-VPlus 工程中进行。先按本机开发指南准备 MSVC、Windows SDK、NDK、Boost、Opus、OpenSSL、JBR、Android SDK 36、Gradle 和本机设备工具。用 PowerShell 7，Python 3.11 最新维护版或更新版本。构建目录是未被其他程序使用的本地目录。下例以空闲短盘符 T 指向工作区内的隔离目录，避免 AIDL 路径编码问题。已有的映射不可覆盖。

- 基础构建仍为 源码/Build.ps1。完整投屏输入需一并编译 linkdesk-server。使用下方 BuildLinkDesk.ps1 可直接完成普通面板、安卓输入和选配组件的部署。
- 部署 iOS 时指定本机 Mirract 1.8.5 解压目录。校验 iPhoneMirror.Core.dll、WirelessHost 和 iUsbBridge 运行时清单。设备框仅按原许可本地使用。不会安装驱动，不包括完整上游管理程序。
- 若选装 DLSS-NR，需要 Skynizz OptiScaler 本地目录和独立的、已取得使用权的模型文件。此处说明开发者离线构建，发行版可在面板点击下载。服务端与客户端用同一版 scrcpy 5.0.1。带机身版本用同一份 scrcpy 源码编译 LinkDesk.Mirror.exe，普通模式保留硬解，选配的 NR 模式在机身合成前处理视频帧。上游原客户端仍用于 OTG 和精简构建。
- 环境变量 DEVICE_TOOLS、APPLE_ROOT、OPTI_ROOT 和 NR_MODEL 在本机设置，路径分别为原设备工具目录、苹果组件目录、OptiScaler 根目录及模型文件。只构建安卓基础投屏时，省略 --ios、--client、-AppleRoot、-OptiRoot 和 -Model。

~~~powershell
py -3 -B -X utf8 tools/get_link_inputs.py T:\ --ios --client
.\源码\BuildLinkDesk.ps1 -Work T:\ -OutputDir 'T:\out' -DeviceToolsRoot $env:DEVICE_TOOLS -AppleRoot $env:APPLE_ROOT -OptiRoot $env:OPTI_ROOT -Model $env:NR_MODEL
.\源码\Build.ps1 -Check -OutputDir 'T:\checks'
.\源码\Build.ps1 -LinkCheck -OutputDir 'T:\out'
& 'T:\out\LinkCheck.exe' 'T:\screens' nr
~~~

### 仅为安卓投屏加入机身

使用同一份锁定目录和屏幕蒙版。下面的步骤不需要安装 iPhoneMirror、Apple 驱动或 DLSS-NR。请在空目录内构建。只下载与锁定哈希匹配的上游素材及许可证，不将这些文件提交到仓库。

~~~powershell
py -3 -B -X utf8 tools/get_link_inputs.py T:\ --ios --client
.\源码\BuildLinkDesk.ps1 -Work T:\ -OutputDir 'T:\phone' -DeviceToolsRoot $env:DEVICE_TOOLS -PhoneFrames
py -3 -B -X utf8 tools/test_frame_catalog.py 'T:\phone'
~~~

### 设备外观回归

仅操作已授权的 Android17 模拟器。先确认当前 adb 序列、安装包签名及哈希，打开 Yun Link 工作台，保持竖屏、自动旋转。下列示例假定模拟器序列是 emulator-5556，使用前核实。测试按单一目标注入 SDL 事件，读回真实投屏和 Android 控件。查询机身蒙版和四角需要 Pillow。每次使用新的空白 ASCII 测试目录或不同起始编号。测试期间会暂时锁定横屏，退出时恢复自由旋转。不要让其他会话接管测试设备。

~~~powershell
.\源码\Build.ps1 -LinkCheck -OutputDir 'T:\out'
& 'T:\out\LinkCheck.exe' 'T:\frame-ui' android-frame
$env:LINKDESK_QA='T:\frame-readback'
$env:LINKDESK_TEST_FRAME='1'
try {
    py -3 -B -X utf8 tools/build_mirror.py T:\ 'T:\out\Screen control miracast' --client
    if ($LASTEXITCODE) { throw 'FrameCheck build failed' }
} finally {
    $env:LINKDESK_TEST_FRAME=$null
}
py -3 -B -X utf8 tools/test_android_frames.py 'T:\out' --serial emulator-5556 --start 110
# 仅限包含增强组件与模型的完整本机测试目录
py -3 -B -X utf8 tools/test_android_frames.py 'T:\out' --serial emulator-5556 --start 130 --nr
~~~

验证脚本分别检查机身原始比例和原屏等比、圆角与开孔遮挡、位置与大小变化、焦点丢失、安卓返回、点按、旋转与退出。正式安装目录不含 LinkCheck.exe、LinkDesk.FrameCheck.exe、测试事件和中间目标文件。实际 Windows 普通入口仍要独立复测。安卓包使用下方 Gradle 工程，确认 DeskHome.kt 和 app/build.gradle 与 AndroidDesk-VPlus 中的维护版本对应。

LinkCheck 仅用于隔离开发输出。运行 balls 需要分别命名为 Android17 和 Android17-Lab 的已授权模拟器。clip 使用私有 WPF DataObject 和真实的 Android17-Lab 调试通道。tools/test_projection.py 与 tools/test_clipboard_link.py 只操作 Android17-Lab。正式投屏程序不包含 SDL 测试事件。安卓构建在工作区的完整 Gradle 工程执行，源文件和生成器都应一致，验签使用 tools/verify-apk.ps1。不要用这些测试代替真实用户输入、实体设备和完整验收。

## 早期构建记录

# 构建 Link 5.7

建议将 [AndroidDesk-Link-5.7-Source.zip](https://github.com/YunxinZeng/Yun-Link/releases/download/v1.2.2-link.5.7/AndroidDesk-Link-5.7-Source.zip) 完整解压到短路径，例如 `D:\AD`。下文的工作目录为包含 `源码` 和 `AndroidDesk-VPlus` 的目录。GitHub 自动生成的 Source code 只含仓库文件。另附的完整源码包包含 Android 整合工程和部分依赖。首次下载其余依赖需要网络。

## Windows x64

使用 PowerShell 7、Visual Studio 的 MSVC x64 和 Roslyn、.NET Framework 4.8、Windows SDK（含 fxc）、Python 3。需要 Boost 1.88 头文件、OpenSSL 3.5.10 x64 开发库和 LLVM clang-cl。本次使用 Android NDK 30.0.16248370 随附的 clang-cl 编译 nanors。OpenSSL 使用 conda-forge 的 `openssl-3.5.10-hcddeb53_0`，把 `ANDROIDDESK_OPENSSL3` 指向解压目录的 Library，保留同级 info/licenses/LICENSE.txt。其他来源和哈希见第三方声明。

### Opus

发布程序使用构建机已有的 1.3.1-12 静态库。该布局在 `ANDROIDDESK_OPUS` 下提供 include、bin\Win64\Release\opus.lib 和 opus_sse41.lib。也可用 Xiph 公开源码构建单个静态库。以下命令使用 x64 Native Tools 命令提示符启动的 PowerShell，需要 CMake 3.31 和 Ninja。

```powershell
# 完整源码包在根目录附带此文件。仅克隆仓库时可从 Xiph 获取。
if (!(Test-Path .\opus-1.3.1.tar.gz)) {
  curl.exe -fLSs https://downloads.xiph.org/releases/opus/opus-1.3.1.tar.gz -o opus-1.3.1.tar.gz
}
if ((Get-FileHash .\opus-1.3.1.tar.gz).Hash -ne '65b58e1e25b2a114157014736a3d9dfeaad8d41be1c8179866f144a2fb44ff9d') { throw 'Opus SHA-256' }
tar.exe -xf opus-1.3.1.tar.gz
Copy-Item .\源码\Native\opus_buildtype.cmake .\opus-1.3.1\
cmake -S opus-1.3.1 -B opus-build -G Ninja -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=OFF
cmake --build opus-build --parallel 6
$env:ANDROIDDESK_OPUS = "$PWD\opus-1.3.1"
$env:ANDROIDDESK_OPUS_LIB = "$PWD\opus-build\opus.lib"
```

官方 tar 包缺少的 [opus_buildtype.cmake](https://github.com/xiph/opus/blob/v1.3.1/opus_buildtype.cmake) 随仓库提供。公开源码构建路径与本地发行库的补丁差异未确认，不能保证逐字节复现。

### 主程序和主机

```powershell
$env:ANDROIDDESK_OPENSSL3 = 'D:\deps\openssl\Library'
$env:ANDROIDDESK_BOOST_INCLUDE = 'D:\deps\boost_1_88_0'
$env:ANDROIDDESK_CLANG_CL = "$env:ANDROID_HOME\ndk\30.0.16248370\toolchains\llvm\prebuilt\windows-x86_64\bin\clang-cl.exe"
.\源码\Build.ps1 -OutputDir "$PWD\out" -LanOnly
Copy-Item .\源码\Install-DeviceTools.* .\out\
```

需要 ADB 工具时，在 out 目录按 README 安装。若已有相同结构的完整可信设备工具目录，也可以在编译时用 `-DeviceToolsRoot D:\deps\DeviceTools` 替换 `-LanOnly`。仅复制白名单文件。测试需要 ADB，命令如下。

```powershell
$env:ANDROIDDESK_ADB = "$PWD\out\adb\adb.exe"
$env:ANDROIDDESK_SCRCPY = "$PWD\out\Screen control miracast\scrcpy.exe"
.\源码\Build.ps1 -Check -OutputDir "$PWD\check"
```

`源码/Native` 下是实际参与构建的主机源文件、上游版权声明与哈希清单。部分上游文件经 `tools/import_*.py` 摘取或调整。普通构建无需重新运行导入工具。请使用新的输出目录，避免替换正在运行的文件。

## Android

需要 Python 3.11、JDK 25 或 Android Studio JBR、Android SDK 平台 36.1、Build Tools 36.0.0、NDK 28.2.13676358、CMake 3.22.1 和 Gradle 9.4.1。设置 JAVA_HOME、ANDROID_HOME。使用完整源码包的 client 可直接构建。

```powershell
$root = $PWD.Path
$env:USBIP_ARCHIVE_DIR = "$root\archives"
Set-Location "$root\client"
.\gradlew.bat :app:assembleNonRootDebug :app:testNonRootDebugUnitTest "-PaudioHapticsSdkDir=$root\audio-haptics" --max-workers=8
```

生成 `client/app/build/outputs/apk/nonRoot/debug/app-nonRoot-debug.apk`。调试签名由本地环境生成。源码包不含开发者的签名私钥、Google 配置和配对记录。Android 仪器测试专用证书和密钥夹具也未打包。如需这些夹具请从下方固定上游提交还原。常规编译与 JVM 单元测试不依赖它们。

### 从 Git 重新生成 Android 工程

- 获取 [Moonlight V+](https://github.com/qiin2333/moonlight-vplus) 的 `94bcac94ae43296cf80c3afc98af22ea224932d0` 并初始化所需子模块。`AndroidDesk-VPlus/sources.lock.json` 校验输入，源目录需保留上游测试夹具。
- 获取 [音频触觉 SDK](https://github.com/AlkaidLab/moonlight-audio-haptics) 的 `b3f97c3bb7500ea7b1985aea568e5c7b40308d3b`，放在 audio-haptics 目录。USB/IP 的四个源归档见完整源码包 archives。其内容对应 Gradle 工程 usbip-backend 的依赖。
- 在仓库根目录执行 `py -3 -B .\AndroidDesk-VPlus\integrate.py D:\deps\vplus D:\AD\client`。目标须为全新目录。使用上面的 Gradle 命令。生成器导入上游代码，合入 AndroidDesk 的原生界面、连接流程、会话与偏好设置。

## 可复现范围

本次在已有依赖缓存的开发机重新生成工程，使用 Gradle 离线构建和测试。编译器、源文件绝对路径、签名与原生链接输入均可能影响哈希。正式下载请核对 Release 中的 SHA256SUMS.txt。仓库不附带真机原始日志、测试配对信息或个人目录，引用本地取证数据的脚本需自行提供对应输入。
