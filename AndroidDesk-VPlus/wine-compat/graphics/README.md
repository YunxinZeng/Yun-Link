# Yun Link · ARM64 图形与窗口工具增量

这两份增量只适配本轮已安装的 Alpine 3.23.8 / Mesa 25.2.7-r1 和 Debian 12.15 ARM64 运行库。均为相对 Linux 根目录的普通文件，未包含程序、游戏或用户数据。保留现有目录、X11 认证和本地会话。请使用 ZIP 文件清单核对目标和哈希，遇到同名异版文件应中止。内含 /bin/ 的常规文件需所有者可执行，其他文件只需所有者读写。先安装 Wine 后再加入 opt/hangover/ 下的文件。避免让后者提前创建兼容包目标目录。

| 增量 | 包含 | 校验记录 | 重新构建 |
| --- | --- | --- | --- |
| graphics.zip | 20 个文件，2,467,946 字节。Alpine swrast、GBM、EGL、GL 工具，Debian Lavapipe、GLVND 厂商配置和诊断工具 | graphics-files.json、verify.json、paths.txt | Python 3.11+ 运行 pack_graphics.py，使用 alpine-add.lock.json 和 debian-add.lock.json |
| x11tools.zip | 5 个文件，226,996 字节。Alpine xdotool、xprop、xwininfo、libxdo、libxkbcommon | x11tools-files.json、verify-x11.json、x11tools-paths.txt | Python 3.11+ 运行 pack_x11tools.py，使用 x11tools.lock.json |

运行时只使用增量包即可。dock_linux.lock.json 为重新制作完整 Alpine 根目录的合并输入参考，不要对已含官方同名链接的新版根再叠加相同增量。构建脚本按固定地址取回并校验 SHA-256。额外核对过 Alpine 包 APKINDEX 的控制区摘要和内嵌 datahash，Debian 包核对过已有 Bookworm Packages 记录。

## X11 和 OpenGL

- 原版 TigerVNC 1.15.0 的 Xvnc 包含 GLX。原启动参数显式关闭了 GLX。更改启动配置后需要重新创建 Xvnc 会话，保留 -nolisten tcp、-rfbport -1、Xauthority 与私有 Unix socket。保留 -extension MIT-SHM，可明确使用 +extension GLX。无需开放间接 GLX。
- Alpine 原有 libgallium-25.2.7.so、libGL.so.1、gbm/dri_gbm.so 和 LLVM 21。软渲染入口缺少 mesa-dri-gallium 与 mesa-gbm，增量将官方别名物化到 usr/lib/dri/swrast_dri.so 和 usr/lib/libgbm.so.1。先在 Alpine 默认环境查看 xdpyinfo、glxinfo -B。Xvnc 和 Alpine 工具不能使用 Debian 的 LD_LIBRARY_PATH 或 Wine 兼容模块。
- Debian 的 libEGL.so.1、libEGL_mesa.so.0、libGLX_mesa.so.0、swrast_dri.so、LLVM 15 已在本轮 117 个依赖中。Hangover 上游通过 EGL_NO_DISPLAY 查询 EGL_KHR_client_get_all_proc_addresses。旧日志提示该扩展缺失时，EGL 库已加载，仍需核实 GLVND 是否在独立目录中发现 Mesa。只在 Wine 的 Debian 环境设置以下值。

```sh
P=/opt/hangover
export LIBGL_ALWAYS_SOFTWARE=1 GALLIUM_DRIVER=llvmpipe
export LIBGL_DRIVERS_PATH="$P/usr/lib/aarch64-linux-gnu/dri"
export __GLX_VENDOR_LIBRARY_NAME=mesa
export __EGL_VENDOR_LIBRARY_FILENAMES="$P/usr/share/yun-gl/egl_mesa.json"
export VK_DRIVER_FILES="$P/usr/share/vulkan/icd.d/lvp_icd.aarch64.json"
```

- 在已配置上述变量和原 Debian 库路径的环境中，用 $P/usr/bin/glxinfo.aarch64-linux-gnu -B、$P/usr/bin/eglinfo.aarch64-linux-gnu 和 $P/usr/bin/vulkaninfo --summary 分别核对 OpenGL、EGL 与 Vulkan。新增的 ICD 仅修正原 Debian 清单中的绝对目录，保留上游版本声明。不能以这些环境变量推断实际成功、硬件加速或帧率。

## 窗口工具

Alpine 中用 xwininfo -root -tree 和 xprop -root _NET_CLIENT_LIST_STACKING _NET_ACTIVE_WINDOW 查看当前应用状态。按本轮已确认的窗口 ID 操作，检查 xprop -id "$id" WM_CLASS _NET_WM_STATE，必要时用 xdotool windowactivate "$id" 聚焦。可对同一窗口用 windowstate --add MAXIMIZED_VERT 和 windowstate --add MAXIMIZED_HORZ；是否响应取决于窗口管理器与程序。

## 验证边界

已将所有新 ELF 的架构、DT_NEEDED 及其传递依赖与真实 Alpine ZIP 和 Debian 117 包的索引逐项比对。两份增量均无旧文件冲突和已知静态依赖缺口。未在本模块工作中操作设备。运行时驱动探测、渲染性能、窗口切换另需用户端会话证据。

[Alpine mesa-dri-gallium](https://pkgs.alpinelinux.org/package/v3.23/main/aarch64/mesa-dri-gallium) · [Mesa 环境变量](https://docs.mesa3d.org/envvars.html) · [Vulkan Loader 驱动选择](https://github.com/KhronosGroup/Vulkan-Loader/blob/main/docs/LoaderDriverInterface.md) · [Hangover 11.16 的 EGL 检查](https://github.com/AndreRH/wine/blob/3ea3a14941b6a122b892c84141ce9662c008081e/dlls/win32u/opengl.c#L988-L1043) · [Xvnc](https://tigervnc.org/doc/Xvnc.html)
