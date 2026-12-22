#!/bin/sh
# Official Hangover on ARM64. Keep Debian libraries in the Wine subprocess only.
P=/opt/hangover
export WINEPREFIX=/root/.wine-hangover-11
export WINELOADER=$P/usr/bin/wine WINESERVER=$P/usr/bin/wineserver
export WINEDLLPATH=$P/usr/lib/wine
export HODLL64=libarm64ecfex.dll HODLL=libwow64fex.dll
export __EGL_VENDOR_LIBRARY_FILENAMES=$P/usr/share/yun-gl/egl_mesa.json
export __GLX_VENDOR_LIBRARY_NAME=mesa
export VK_DRIVER_FILES=$P/usr/share/vulkan/icd.d/lvp_icd.aarch64.json
export LIBGL_DRIVERS_PATH=$P/usr/lib/aarch64-linux-gnu/dri
export LIBGL_ALWAYS_SOFTWARE=1 GALLIUM_DRIVER=llvmpipe
export WINEDEBUG=-all,err+all
export WINEDLLOVERRIDES="winemenubuilder.exe,mscoree,mshtml="
export PATH=$P/usr/bin:$PATH
export LD_LIBRARY_PATH=$P/lib/aarch64-linux-gnu:$P/usr/lib/aarch64-linux-gnu:$P/usr/lib/aarch64-linux-gnu/pulseaudio:$P/usr/lib/wine/aarch64-unix
echo "Yun Link  /  Hangover 11.16  /  ARM64"
if [ ! -f "$WINEPREFIX/system.reg" ]; then
    echo "First start: setting up the Windows environment. This may take a few minutes."
fi
export LD_PRELOAD=$P/libyunwinecompat.so
exec "$WINELOADER" "$@"

