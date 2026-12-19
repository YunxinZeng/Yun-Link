# Yun Link 底座版的 Wine 兼容组件

libyunwinecompat.so 由 DroidDeck 项目的 Linux 兼容模块 noexec.c 原样编译。DroidDeck 贡献者保留原版权。组件按项目的 GNU GPL 第 3 版提供，完整许可见同目录 LICENSE。不包含 DroidDeck 应用、桌面、商店或其安装包。

- [DroidDeck 原始源码](https://github.com/Droid-Deck/DroidDeck/blob/1b4c4515f85f1d187e042abd4cd95db62368c654/tools/linuxfs/preload/noexec.c)
- [上游说明及署名](https://github.com/Droid-Deck/DroidDeck/blob/1b4c4515f85f1d187e042abd4cd95db62368c654/README.md#credits-and-licence)
- [GPLv3 许可](https://github.com/Droid-Deck/DroidDeck/blob/1b4c4515f85f1d187e042abd4cd95db62368c654/LICENSE)

将 build.py、inputs.lock.json、LICENSE 和 noexec.c 放在同一目录。在已安装 Android NDK 28.2.13676358 的 Windows x64 主机运行 py -3 -B build.py。所需的 Debian 12 ARM64 编译输入为 libc6、libc6-dev、linux-libc-dev 和 libgcc-12-dev。首次获取使用 inputs.lock.json 中的官方地址，已有相同文件时可离线构建。依赖版本分别为 glibc 2.36-9+deb12u14、Linux 6.1.176-1 和 GCC 12.2.0-14+deb12u1。

适用范围为 Yun Link 中 Hangover Wine 的 Debian ARM64 glibc 环境。没有修改系统配置、安全策略和其他应用。此独立构建不包含 DroidDeck 其余的会话组件或 FEX 补丁。使用结果依赖目标内核、设备和应用权限。

本机锁定输入重建哈希一致。源码 SHA-256 为 f46c6a2e7147d276f85674a8974cb15b2b2011f9fc30e49d4260600aadfe2b0e，库文件 SHA-256 为 50c36c8c9106a4f0f977caf3f73f1f7f2406596f4e6762c99c7738f4586ebb3f。
