# Yun Link 1.4.0 · 对应源码与构建入口

本版提供 Windows x64 完整包和 Android nonRootRelease 安装包。当前标签包含产品全部增量、原始修改、构建脚本和许可。使用自己的签名，切勿上传签名密钥。

- 见 [BUILD.md](BUILD.md) 和 [Android 修改与许可](AndroidDesk-VPlus/NOTICE.md)。先获取 [V+ 锁定源码与子模块](https://github.com/qiin2333/moonlight-vplus/tree/94bcac94ae43296cf80c3afc98af22ea224932d0)，使用 AndroidDesk-VPlus/integrate.py 从上游源目录生成新工程，使用 :app:assembleNonRootRelease 构建。product 目录及 Dock*.kt 已含本版改动。运行库构建及输入清单见 dock_linux.py、dock_linux.lock.json、dockguest_assets.py 和 [Wine 兼容层](AndroidDesk-VPlus/wine-compat)。
- Windows 使用 源码/Build.ps1 和 BuildLinkDesk.ps1，复用 [Foundation 源码](https://github.com/AlkaidLab/foundation-sunshine/tree/92e8a850158e50b8b78e43c8bb9668b1be7b7a36) 的修改在 [Native](源码/Native)。[上一版的完整基础工程和依赖](https://github.com/YunxinZeng/Yun-Link/releases/download/v1.3.1/Yun-Link-1.3.1-Source.zip) 供获取未变的依赖，本次产品源码以本标签为准。[第三方声明](THIRD-PARTY-NOTICES.txt) 和 [scrcpy](https://github.com/Genymobile/scrcpy/tree/v5.0.1)。
- [Tiny Core、SeaBIOS 与 v86 源码](AndroidDesk-VPlus/product/app/src/main/assets/dockguest/notices.txt) · [noVNC](https://github.com/novnc/noVNC/tree/v1.6.0) · [Termux 构建配方及补丁历史](https://github.com/termux/termux-packages/tree/master/packages) 对应 proot 5.1.107.105、libandroid-shmem 0.7、libtalloc 2.5.0。Debian 图形组件的源码为 [Mesa](https://deb.debian.org/debian/pool/main/m/mesa/)、[Mesa demos](https://deb.debian.org/debian/pool/main/m/mesa-demos/)、[Vulkan tools](https://deb.debian.org/debian/pool/main/v/vulkan-tools/)，见 [版本锁定](AndroidDesk-VPlus/wine-compat/graphics/debian-add.lock.json)。
- 如有对应源文件或镜像不可访问，请在 [Issues](https://github.com/YunxinZeng/Yun-Link/issues) 标注本标签、文件及版本。

## Alpine 3.23 aarch64 源码

按实际 minirootfs 安装数据库及 APK 的 .PKGINFO 索引。各链接指向构建时提交的源码目录，内含补丁、APKBUILD 的 source 列表、校验值及构建命令。上游源码归档也可按文件名从 [Alpine distfiles](https://distfiles.alpinelinux.org/distfiles/v3.23/) 获取。

| 软件 | 版本 | 许可 | 构建配方和源文件 |
| --- | --- | --- | --- |
| alpine-baselayout | 3.7.2-r0 | GPL-2.0-only | [alpine-baselayout](https://github.com/alpinelinux/aports/tree/15b3b78187b3808104f98f765e9632e0b09281a7/main/alpine-baselayout) |
| alpine-baselayout-data | 3.7.2-r0 | GPL-2.0-only | [alpine-baselayout](https://github.com/alpinelinux/aports/tree/15b3b78187b3808104f98f765e9632e0b09281a7/main/alpine-baselayout) |
| alpine-keys | 2.6-r0 | MIT | [alpine-keys](https://github.com/alpinelinux/aports/tree/b9f23becced4d7b3ccc0fa0f28530243ccd314a0/main/alpine-keys) |
| alpine-release | 3.23.8-r0 | MIT | [alpine-base](https://github.com/alpinelinux/aports/tree/76ca532f19680bcc9b73d7efb1aa09da3d6624ed/main/alpine-base) |
| aom-libs | 3.14.1-r0 | BSD-2-Clause AND custom | [aom](https://github.com/alpinelinux/aports/tree/ab59db22db1f671fb8e69c79d4a10c273c862292/main/aom) |
| apk-tools | 3.0.9-r0 | GPL-2.0-only | [apk-tools](https://github.com/alpinelinux/aports/tree/05ef6bb10e5601141779c430a88e98b2d9728e14/main/apk-tools) |
| brotli-libs | 1.2.1-r0 | MIT | [brotli](https://github.com/alpinelinux/aports/tree/613a63bfdea80e8e7ab904805c95e19beedbcde3/main/brotli) |
| busybox | 1.37.0-r30 | GPL-2.0-only | [busybox](https://github.com/alpinelinux/aports/tree/1e823a60eb85606954b3a5af5f8e5bbd1ea680cf/main/busybox) |
| busybox-binsh | 1.37.0-r30 | GPL-2.0-only | [busybox](https://github.com/alpinelinux/aports/tree/1e823a60eb85606954b3a5af5f8e5bbd1ea680cf/main/busybox) |
| ca-certificates-bundle | 20261020-r0 | MPL-2.0 AND MIT | [ca-certificates](https://github.com/alpinelinux/aports/tree/ac857c298f6fd212498ce76bb87836d940cdba2d/main/ca-certificates) |
| encodings | 1.1.0-r0 | Public Domain | [encodings](https://github.com/alpinelinux/aports/tree/c690d2215724c06db60faa7a7de4b8f0d2720682/main/encodings) |
| fluxbox | 1.3.7-r8 | MIT | [fluxbox](https://github.com/alpinelinux/aports/tree/183b05ebd06982213390b68167dbff263d40bb26/community/fluxbox) |
| font-alias | 1.0.5-r0 | custom | [font-alias](https://github.com/alpinelinux/aports/tree/ae9232982eb677d120e663a4ead0cabc81b244d8/main/font-alias) |
| font-cursor-misc | 1.0.4-r1 | Public Domain | [font-cursor-misc](https://github.com/alpinelinux/aports/tree/b24a4cdf2a2e4b41de4d78979aa9aae0d1383ebc/main/font-cursor-misc) |
| font-dejavu | 2.37-r6 | Bitstream-Vera | [font-dejavu](https://github.com/alpinelinux/aports/tree/59420f440b2e664f7be1a6e135a3175aab56cd51/main/font-dejavu) |
| font-misc-misc | 1.1.3-r1 | Public Domain | [font-misc-misc](https://github.com/alpinelinux/aports/tree/b24a4cdf2a2e4b41de4d78979aa9aae0d1383ebc/main/font-misc-misc) |
| fontconfig | 2.17.1-r0 | MIT | [fontconfig](https://github.com/alpinelinux/aports/tree/a4cef7ffeb3d7da066e5e50737a9320d1af7d583/main/fontconfig) |
| freetype | 2.14.3-r0 | FTL OR GPL-2.0-or-later | [freetype](https://github.com/alpinelinux/aports/tree/aee2527f036d5c2764df16f8d12a3a9f3b47c940/main/freetype) |
| giflib | 5.2.2-r2 | MIT | [giflib](https://github.com/alpinelinux/aports/tree/8081f5aafd42d9e5871040061c3d6e5a0a01be32/main/giflib) |
| gmp | 6.3.0-r4 | LGPL-3.0-or-later OR GPL-2.0-or-later | [gmp](https://github.com/alpinelinux/aports/tree/8bfc27fafbf6c27761b150c571c3075a5a3db0de/main/gmp) |
| gnutls | 3.8.14-r0 | LGPL-2.1-or-later | [gnutls](https://github.com/alpinelinux/aports/tree/b4b021ee221fb3ef92450f39b3e8b705bd3861be/main/gnutls) |
| hwdata-pci | 0.401-r0 | GPL-2.0-or-later OR XFree86-1.1 | [hwdata](https://github.com/alpinelinux/aports/tree/fb9b8f31ea1b00d9ec53cddb3efeef71100a57dc/main/hwdata) |
| imlib2 | 1.12.4-r1 | Imlib2 | [imlib2](https://github.com/alpinelinux/aports/tree/140c13794cfc436c2e42de75695185b01e22daec/main/imlib2) |
| libapk | 3.0.9-r0 | GPL-2.0-only | [apk-tools](https://github.com/alpinelinux/aports/tree/05ef6bb10e5601141779c430a88e98b2d9728e14/main/apk-tools) |
| libbsd | 0.12.2-r0 | BSD-3-Clause | [libbsd](https://github.com/alpinelinux/aports/tree/02365e78d654a7beb23fd35d7d69f4a649009ede/main/libbsd) |
| libbz2 | 1.0.8-r6 | bzip2-1.0.6 | [bzip2](https://github.com/alpinelinux/aports/tree/33283848034c9885d984c8e8697c645c57324938/main/bzip2) |
| libcrypto3 | 3.5.9-r0 | Apache-2.0 | [openssl](https://github.com/alpinelinux/aports/tree/adcf4978067013c3c0917e54542f3b762d7bfc48/main/openssl) |
| libde265 | 1.0.16-r0 | LGPL-3.0-or-later | [libde265](https://github.com/alpinelinux/aports/tree/221bec134d57a90a9e490526e2efb157af341ff7/main/libde265) |
| libdrm | 2.4.131-r0 | MIT | [libdrm](https://github.com/alpinelinux/aports/tree/d92e0c6152e19538eb19b3758fddcde4d5bfd2b7/main/libdrm) |
| libelf | 0.194-r0 | GPL-3.0-or-later AND ( GPL-2.0-or-later OR LGPL-3.0-or-later ) | [elfutils](https://github.com/alpinelinux/aports/tree/259dc49ec841e9c3c74fdae2f047e07ceb7035e8/main/elfutils) |
| libexpat | 2.11.0-r0 | MIT | [expat](https://github.com/alpinelinux/aports/tree/e6cf53fbaa7a1a570c9e87289c437a98d76b0f98/main/expat) |
| libffi | 3.8.3-r0 | MIT | [libffi](https://github.com/alpinelinux/aports/tree/e2b2fbfbf7ce6fdcc21a18ae979e0a2317e8882d/main/libffi) |
| libfontenc | 1.1.10-r0 | MIT | [libfontenc](https://github.com/alpinelinux/aports/tree/a808fdc737ce5799d04e576f8d5c5d82ea63400c/main/libfontenc) |
| libgcc | 15.2.0-r2 | GPL-2.0-or-later AND LGPL-2.1-or-later | [gcc](https://github.com/alpinelinux/aports/tree/7fa6e7fd3465c5ff89cc33a56d20bf4d59105aaf/main/gcc) |
| libheif | 1.23.0-r0 | LGPL-3.0-or-later | [libheif](https://github.com/alpinelinux/aports/tree/522921c532dfce95d781860603291f6535cf6d91/main/libheif) |
| libice | 1.1.2-r0 | X11 | [libice](https://github.com/alpinelinux/aports/tree/d4941e833167c30aa1172e6d8420d084698254ab/main/libice) |
| libid3tag | 0.16.3-r0 | GPL-2.0-or-later | [libid3tag](https://github.com/alpinelinux/aports/tree/6a56a74cb41e59aea34800094f3e6205ccb4655f/main/libid3tag) |
| libidn2 | 2.3.8-r0 | GPL-2.0-or-later OR LGPL-3.0-or-later | [libidn2](https://github.com/alpinelinux/aports/tree/8240e09aa2fdd8f9979b2016be082273965aff0c/main/libidn2) |
| libjpeg-turbo | 3.1.2-r0 | BSD-3-Clause AND IJG AND Zlib | [libjpeg-turbo](https://github.com/alpinelinux/aports/tree/2398baae02b58ff3a036914305607a6c573fba68/main/libjpeg-turbo) |
| libmd | 1.1.0-r0 | BSD-3-Clause AND BSD-2-Clause AND ISC AND Beerware AND Public Domain | [libmd](https://github.com/alpinelinux/aports/tree/73e716067b9edc32c4cc7818cb7d206e57fdde15/main/libmd) |
| libncursesw | 6.5_p20251123-r0 | X11 | [ncurses](https://github.com/alpinelinux/aports/tree/f7479f62dcb52ace52d99650c80de275010ec3ac/main/ncurses) |
| libpciaccess | 0.18.1-r1 | X11 | [libpciaccess](https://github.com/alpinelinux/aports/tree/8780c9e0d8529584ddb2c94b97afac3559b14b7b/main/libpciaccess) |
| libpng | 1.6.59-r0 | Libpng | [libpng](https://github.com/alpinelinux/aports/tree/4f01c4a6e0c85abf2ad075b9cbf1e6df4a4921a4/main/libpng) |
| libsharpyuv | 1.6.0-r0 | BSD-3-Clause | [libwebp](https://github.com/alpinelinux/aports/tree/af8b48fabd19b69b00f5efe192f461896a38cf74/main/libwebp) |
| libsm | 1.2.6-r0 | MIT | [libsm](https://github.com/alpinelinux/aports/tree/4eaa957537767ad0344894ad0e609068b26bf85d/main/libsm) |
| libssl3 | 3.5.9-r0 | Apache-2.0 | [openssl](https://github.com/alpinelinux/aports/tree/adcf4978067013c3c0917e54542f3b762d7bfc48/main/openssl) |
| libstdc++ | 15.2.0-r2 | GPL-2.0-or-later AND LGPL-2.1-or-later | [gcc](https://github.com/alpinelinux/aports/tree/7fa6e7fd3465c5ff89cc33a56d20bf4d59105aaf/main/gcc) |
| libtasn1 | 4.21.0-r0 | LGPL-2.1-or-later | [libtasn1](https://github.com/alpinelinux/aports/tree/d24da2882e7c664f0896af597d09a6ec0c6d1658/main/libtasn1) |
| libunistring | 1.4.1-r0 | GPL-2.0-or-later OR LGPL-3.0-or-later | [libunistring](https://github.com/alpinelinux/aports/tree/cd5407e1341869af38d836fe83f9dbc98799f43a/main/libunistring) |
| libuuid | 2.41.6-r1 | BSD-3-Clause | [util-linux](https://github.com/alpinelinux/aports/tree/96f05433b217acf92bee031df551b10d8b3a1ec2/main/util-linux) |
| libwebp | 1.6.0-r0 | BSD-3-Clause | [libwebp](https://github.com/alpinelinux/aports/tree/af8b48fabd19b69b00f5efe192f461896a38cf74/main/libwebp) |
| libwebpdemux | 1.6.0-r0 | BSD-3-Clause | [libwebp](https://github.com/alpinelinux/aports/tree/af8b48fabd19b69b00f5efe192f461896a38cf74/main/libwebp) |
| libx11 | 1.8.12-r1 | X11 | [libx11](https://github.com/alpinelinux/aports/tree/052db120ba31c42adbabf71c79f7192b769afc87/main/libx11) |
| libxau | 1.0.12-r0 | MIT | [libxau](https://github.com/alpinelinux/aports/tree/6bd45b53fb316dc01bda59f5feaf1e127eb64f22/main/libxau) |
| libxaw | 1.0.16-r1 | MIT | [libxaw](https://github.com/alpinelinux/aports/tree/614e9166706cec427fc3d907b8d981390a42e088/main/libxaw) |
| libxcb | 1.17.0-r1 | MIT | [libxcb](https://github.com/alpinelinux/aports/tree/31f4b3d77ed540ea6a73d15be18002af5552010c/main/libxcb) |
| libxcursor | 1.2.3-r0 | MIT | [libxcursor](https://github.com/alpinelinux/aports/tree/1d6d12ed6f5cc1fc2e382d0bdc6fc90712745e8a/main/libxcursor) |
| libxcvt | 0.1.3-r0 | custom | [libxcvt](https://github.com/alpinelinux/aports/tree/6bd45b53fb316dc01bda59f5feaf1e127eb64f22/community/libxcvt) |
| libxdamage | 1.1.6-r5 | MIT | [libxdamage](https://github.com/alpinelinux/aports/tree/614e9166706cec427fc3d907b8d981390a42e088/main/libxdamage) |
| libxdmcp | 1.1.5-r1 | MIT | [libxdmcp](https://github.com/alpinelinux/aports/tree/614e9166706cec427fc3d907b8d981390a42e088/main/libxdmcp) |
| libxext | 1.3.6-r2 | MIT | [libxext](https://github.com/alpinelinux/aports/tree/614e9166706cec427fc3d907b8d981390a42e088/main/libxext) |
| libxfixes | 6.0.2-r0 | MIT | [libxfixes](https://github.com/alpinelinux/aports/tree/9d33b3af389f39ad78c80e3274aaf5adbbdb8150/main/libxfixes) |
| libxfont2 | 2.0.7-r0 | MIT | [libxfont2](https://github.com/alpinelinux/aports/tree/82328476b26cd74c105f4759a9cd9c271b5bb75f/community/libxfont2) |
| libxft | 2.3.9-r0 | MIT | [libxft](https://github.com/alpinelinux/aports/tree/9a4062b0f278b43370faa58195206c5ef94e7899/main/libxft) |
| libxi | 1.8.2-r0 | MIT AND X11 | [libxi](https://github.com/alpinelinux/aports/tree/c8f6e25cf06e780fa669e89d6b1468edeac5714b/main/libxi) |
| libxinerama | 1.1.5-r4 | MIT | [libxinerama](https://github.com/alpinelinux/aports/tree/614e9166706cec427fc3d907b8d981390a42e088/main/libxinerama) |
| libxkbcommon | 1.12.2-r0 | MIT AND MIT-open-group AND HPND AND HPND-sell-variant AND LicenseRef-digital-equipment-corporation | [libxkbcommon](https://github.com/alpinelinux/aports/tree/feaed89653e3a803870e19d6ec47f41a84bed515/main/libxkbcommon) |
| libxkbfile | 1.1.3-r0 | MIT | [libxkbfile](https://github.com/alpinelinux/aports/tree/b1d387b24ddf55940c59aff7cc326d1df88f7ed6/main/libxkbfile) |
| libxml2 | 2.13.9-r2 | MIT | [libxml2](https://github.com/alpinelinux/aports/tree/0a3b06bd3e73ef654de3690368854646d50dc466/main/libxml2) |
| libxmu | 1.2.1-r0 | MIT | [libxmu](https://github.com/alpinelinux/aports/tree/02a824efdb1a6591d6be6f91c41a3431e7748b38/main/libxmu) |
| libxpm | 3.5.19-r0 | X11 | [libxpm](https://github.com/alpinelinux/aports/tree/d6f442e3c00ca4c16b383d7fad5fa5cb78704a78/main/libxpm) |
| libxrandr | 1.5.4-r1 | MIT | [libxrandr](https://github.com/alpinelinux/aports/tree/614e9166706cec427fc3d907b8d981390a42e088/main/libxrandr) |
| libxrender | 0.9.12-r0 | MIT | [libxrender](https://github.com/alpinelinux/aports/tree/74030d4140b68e8d4d36a357751f156ab31840c2/main/libxrender) |
| libxshmfence | 1.3.3-r0 | MIT | [libxshmfence](https://github.com/alpinelinux/aports/tree/8bac74716d06c84627ab02d101fd9d2bafd0a34c/main/libxshmfence) |
| libxt | 1.3.1-r0 | MIT | [libxt](https://github.com/alpinelinux/aports/tree/60222ebeadec75e483e49194130c6963d0fcbf75/main/libxt) |
| libxtst | 1.2.5-r0 | MIT | [libxtst](https://github.com/alpinelinux/aports/tree/f285d63f704f8e1c74e14ca7abceb419383922c9/main/libxtst) |
| libxxf86vm | 1.1.7-r0 | MIT | [libxxf86vm](https://github.com/alpinelinux/aports/tree/df524ecbbafceb33e493d33f0d8105aa059374d0/main/libxxf86vm) |
| linux-pam | 1.7.1-r2 | BSD-3-Clause | [linux-pam](https://github.com/alpinelinux/aports/tree/4ef877c167a641c30520d7e7a7feeefedcbc53fa/main/linux-pam) |
| llvm21-libs | 21.1.2-r1 | Apache-2.0 | [llvm21](https://github.com/alpinelinux/aports/tree/f666be231749626f0feecadb7a04dd3ea2ef2e66/main/llvm21) |
| mesa | 25.2.7-r1 | MIT AND SGI-B-2.0 AND BSL-1.0 | [mesa](https://github.com/alpinelinux/aports/tree/23b68adf73ba245a6db00f1fa4779a29ad00c6f1/main/mesa) |
| mesa-dri-gallium | 25.2.7-r1 | MIT AND SGI-B-2.0 AND BSL-1.0 | [mesa](https://github.com/alpinelinux/aports/tree/23b68adf73ba245a6db00f1fa4779a29ad00c6f1/main/mesa) |
| mesa-egl | 25.2.7-r1 | MIT AND SGI-B-2.0 AND BSL-1.0 | [mesa](https://github.com/alpinelinux/aports/tree/23b68adf73ba245a6db00f1fa4779a29ad00c6f1/main/mesa) |
| mesa-gbm | 25.2.7-r1 | MIT AND SGI-B-2.0 AND BSL-1.0 | [mesa](https://github.com/alpinelinux/aports/tree/23b68adf73ba245a6db00f1fa4779a29ad00c6f1/main/mesa) |
| mesa-gl | 25.2.7-r1 | MIT AND SGI-B-2.0 AND BSL-1.0 | [mesa](https://github.com/alpinelinux/aports/tree/23b68adf73ba245a6db00f1fa4779a29ad00c6f1/main/mesa) |
| mesa-gles | 25.2.7-r1 | MIT AND SGI-B-2.0 AND BSL-1.0 | [mesa](https://github.com/alpinelinux/aports/tree/23b68adf73ba245a6db00f1fa4779a29ad00c6f1/main/mesa) |
| mesa-utils | 9.0.0-r6 | custom | [mesa-demos](https://github.com/alpinelinux/aports/tree/6bd45b53fb316dc01bda59f5feaf1e127eb64f22/community/mesa-demos) |
| mkfontscale | 1.2.3-r1 | MIT | [mkfontscale](https://github.com/alpinelinux/aports/tree/d3b558e1b8572decb53ac74fe4f3a5393fdb2eb9/main/mkfontscale) |
| motif | 2.3.8-r3 | LGPL-2.1-or-later | [motif](https://github.com/alpinelinux/aports/tree/c884c1f3642e96d7de6d905b828170db5bdd2c56/community/motif) |
| musl | 1.2.5-r24 | MIT | [musl](https://github.com/alpinelinux/aports/tree/fd05fc094264bce4fb76efc6c7f61ba4abfcb609/main/musl) |
| musl-utils | 1.2.5-r24 | MIT AND BSD-2-Clause AND GPL-2.0-or-later | [musl](https://github.com/alpinelinux/aports/tree/fd05fc094264bce4fb76efc6c7f61ba4abfcb609/main/musl) |
| ncurses-terminfo-base | 6.5_p20251123-r0 | X11 | [ncurses](https://github.com/alpinelinux/aports/tree/f7479f62dcb52ace52d99650c80de275010ec3ac/main/ncurses) |
| nedit | 5.7-r2 | GPL-2.0-or-later | [nedit](https://github.com/alpinelinux/aports/tree/3d2d468c4816a56374e2f7c8ce98be1af7641809/community/nedit) |
| nettle | 3.10.2-r0 | GPL-2.0-or-later OR LGPL-3.0-or-later | [nettle](https://github.com/alpinelinux/aports/tree/bf898e6d067c1c0ecc0f5ff39c79fc893399acd8/main/nettle) |
| numactl | 2.0.18-r0 | LGPL-2.1-only | [numactl](https://github.com/alpinelinux/aports/tree/1800f4f0060aa17fbe10686a0a66161b216c5bf9/main/numactl) |
| p11-kit | 0.26.2-r0 | BSD-3-Clause | [p11-kit](https://github.com/alpinelinux/aports/tree/aed5e711c81fd743df6b736f30c43625410b613b/main/p11-kit) |
| pixman | 0.46.4-r0 | MIT | [pixman](https://github.com/alpinelinux/aports/tree/9337ac809a431f004386ea3e279e3d55f770e7d3/main/pixman) |
| pkgconf | 2.5.1-r0 | ISC | [pkgconf](https://github.com/alpinelinux/aports/tree/c6f80aa8e59c70d19e2d556c526f151656058536/main/pkgconf) |
| scanelf | 1.3.8-r2 | GPL-2.0-only | [pax-utils](https://github.com/alpinelinux/aports/tree/3912b4fa83437852312ad3c37a00229ff59fab1c/main/pax-utils) |
| skalibs-libs | 2.14.4.0-r0 | ISC | [skalibs](https://github.com/alpinelinux/aports/tree/b9c5072464571b09666b65869410ee3d40d2ebb2/main/skalibs) |
| spirv-tools | 1.4.321.0-r1 | Apache-2.0 | [spirv-tools](https://github.com/alpinelinux/aports/tree/94ac3ba7cbdcf6eac6dfe663d0724a32fa528374/main/spirv-tools) |
| ssl_client | 1.37.0-r30 | GPL-2.0-only | [busybox](https://github.com/alpinelinux/aports/tree/1e823a60eb85606954b3a5af5f8e5bbd1ea680cf/main/busybox) |
| tiff | 4.7.2-r0 | libtiff | [tiff](https://github.com/alpinelinux/aports/tree/cb8252e3e3ee164afa9d059131ad7c3a91a34485/main/tiff) |
| tigervnc | 1.15.0-r2 | GPL-2.0-or-later | [tigervnc](https://github.com/alpinelinux/aports/tree/a09825449dc82baee0073965af1703e826977b8c/community/tigervnc) |
| util-macros | 1.20.2-r0 | MIT | [util-macros](https://github.com/alpinelinux/aports/tree/ff5bcaba738490af891f11024ced8940d8f9eeb4/main/util-macros) |
| utmps-libs | 0.1.3.1-r0 | ISC | [utmps](https://github.com/alpinelinux/aports/tree/b8ca1510561d9fa9594fd4e3b5223d7749e6da0a/main/utmps) |
| wayland-libs-client | 1.24.0-r0 | MIT | [wayland](https://github.com/alpinelinux/aports/tree/2c042d546b8af1e94b7f86fe80e2c0fa14933ee9/main/wayland) |
| x265-libs | 4.1-r0 | GPL-2.0-or-later | [x265](https://github.com/alpinelinux/aports/tree/d3b7a03815c4db9a1561bcad406ade4209c08145/main/x265) |
| xauth | 1.1.4-r0 | custom | [xauth](https://github.com/alpinelinux/aports/tree/47f028ffb10fb6d158468f208c2fa12f85d59a85/community/xauth) |
| xcalc | 1.1.2-r0 | MIT | [xcalc](https://github.com/alpinelinux/aports/tree/796e9f0e433fc86de572625b99e7a375af213909/community/xcalc) |
| xclock | 1.1.1-r0 | MIT | [xclock](https://github.com/alpinelinux/aports/tree/ad6d1895f36ecd31ead43cfba17fffeb25c9735f/community/xclock) |
| xdotool | 4.20251130.1-r0 | BSD-3-Clause | [xdotool](https://github.com/alpinelinux/aports/tree/a877433831569801ae1361e0c4e3dc396bd393b4/community/xdotool) |
| xdpyinfo | 1.4.0-r0 | custom | [xdpyinfo](https://github.com/alpinelinux/aports/tree/743b0d2f60b7518aa3e531ea7d407667f96e2818/community/xdpyinfo) |
| xeyes | 1.3.1-r0 | MIT | [xeyes](https://github.com/alpinelinux/aports/tree/30c1e6d4b7e637ea2de362e08346cc2fdd243bed/community/xeyes) |
| xkbcomp | 1.5.0-r0 | MIT | [xkbcomp](https://github.com/alpinelinux/aports/tree/062a476c0c2e5a84a7abca381d6465c0c2d530df/main/xkbcomp) |
| xkeyboard-config | 2.46-r0 | MIT | [xkeyboard-config](https://github.com/alpinelinux/aports/tree/e41306ff207a0d0a580c88ab8a9e7d6258281392/main/xkeyboard-config) |
| xmessage | 1.0.7-r0 | MIT | [xmessage](https://github.com/alpinelinux/aports/tree/c9b0213d9578751e3db2bd15d9bbe0b144323aec/community/xmessage) |
| xprop | 1.2.8-r0 | MIT | [xprop](https://github.com/alpinelinux/aports/tree/6867e384dbfbd0b8efadbca989e9778190e89496/community/xprop) |
| xrandr | 1.5.3-r0 | MIT | [xrandr](https://github.com/alpinelinux/aports/tree/4c327c1f4af3b19d2b65168c241e271881746d73/community/xrandr) |
| xsetroot | 1.1.3-r1 | MIT | [xsetroot](https://github.com/alpinelinux/aports/tree/e1b77cbba8275696e70cc7c1c4c8d25961f84393/community/xsetroot) |
| xterm | 403-r0 | MIT | [xterm](https://github.com/alpinelinux/aports/tree/3a6c3ed539c6fa9d97e3f01d363b41d95b8399fa/community/xterm) |
| xwininfo | 1.1.6-r0 | MIT | [xwininfo](https://github.com/alpinelinux/aports/tree/55a9d95d44c8c4830342df61685d7f3f97a5b4e6/community/xwininfo) |
| xz-libs | 5.8.5-r0 | GPL-2.0-or-later AND 0BSD AND Public-Domain AND LGPL-2.1-or-later | [xz](https://github.com/alpinelinux/aports/tree/1137b8a4ee2b8779a338cffc8c2ce69460a1d547/main/xz) |
| zlib | 1.3.2-r1 | Zlib | [zlib](https://github.com/alpinelinux/aports/tree/b92621a82657b055485976b304462bddf9aa9183/main/zlib) |
| zstd-libs | 1.6.0-r1 | BSD-3-Clause OR GPL-2.0-or-later | [zstd](https://github.com/alpinelinux/aports/tree/7977bff716a0f7cf852fc81277b36d6e6e8d47b3/main/zstd) |
