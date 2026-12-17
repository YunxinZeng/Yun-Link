# 构建 Link 5.4

建议将 [AndroidDesk-Link-5.4-Source.zip](https://github.com/YunxinZeng/AndroidDesk/releases/download/v1.2.2-link.5.4/AndroidDesk-Link-5.4-Source.zip) 完整解压到短路径，例如 `D:\AD`。下文的工作目录为包含 `源码` 和 `AndroidDesk-VPlus` 的目录。GitHub 自动生成的 Source code 只含仓库文件。另附的完整源码包包含 Android 整合工程和部分依赖。首次下载其余依赖需要网络。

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
