#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-only
"""Rebuild the isolated Wine compatibility component in this folder.
Windows: py -3 -B build.py (Android SDK ndk/28.2.13676358).
Requires only the Python standard library and that installed toolchain.
"""
import hashlib
import io
import json
import os
from pathlib import Path, PurePosixPath
import subprocess
import tarfile
from urllib.request import urlopen

BASE = Path(__file__).resolve().parent
os.chdir(BASE)
NDK = "28.2.13676358"
ndk = Path(os.environ.get("ANDROID_SDK_ROOT") or os.environ.get("ANDROID_HOME")
           or Path(os.environ["LOCALAPPDATA"]) / "Android" / "Sdk") / "ndk" / NDK
tools = ndk / "toolchains/llvm/prebuilt/windows-x86_64/bin"
compiler, linker = tools / "clang.exe", tools / "ld.lld.exe"
expected = {
    compiler: "7d31c6f6fad98987b6c9d21b800afaa8b3e37f052e94aaddc941d42ff2a35579",
    linker: "3208134dfd067fb969f8d052db5da2e9e44802e239494e051113d81ce8700e83"
}
for exe, digest in expected.items():
    if hashlib.sha256(exe.read_bytes()).hexdigest() != digest:
        raise SystemExit(f"Unexpected NDK {exe.name}")

def unpack(raw):
    """Take just build-time headers and glibc crt objects from signed-index inputs."""
    ar = io.BytesIO(raw)
    if ar.read(8) != b"!<arch>\n":
        raise ValueError("ar format")
    while header := ar.read(60):
        size = int(header[48:58])
        member = ar.read(size)
        if size % 2:
            ar.read(1)
        if not header.startswith(b"data.tar."):
            continue
        with tarfile.open(fileobj=io.BytesIO(member), mode="r:*") as tf:
            for entry in tf:
                path = PurePosixPath(entry.name)
                if not entry.isfile() or path.is_absolute() or ".." in path.parts:
                    continue
                if not (entry.name.startswith("./usr/include/") or path.name in {
                     "libc.so.6", "libc_nonshared.a", "crtbeginS.o", "crtendS.o", "crti.o",
                     "crtn.o", "ld-linux-aarch64.so.1"}):
                    continue
                dest = Path("sysroot") / path
                dest.parent.mkdir(exist_ok=True, parents=True)
                with tf.extractfile(entry) as src:
                    dest.write_bytes(src.read())
        return
    raise ValueError("No data member")

for entry in json.loads(Path("inputs.lock.json").read_bytes()):
    file = Path(entry["name"])
    if file.exists():
        raw = file.read_bytes()
    else:
        with urlopen(entry["url"], timeout=90) as resp:
            raw = resp.read(8 << 20)
    if hashlib.sha256(raw).hexdigest() != entry["sha256"]:
        raise SystemExit(f"Checksum failure: {file.name}")
    if not file.exists():
        file.write_bytes(raw)
    if file.suffix == ".deb":
        unpack(raw)

os.environ["TMP"] = os.environ["TEMP"] = str(BASE)
os.environ["SOURCE_DATE_EPOCH"] = "0"
resource = subprocess.check_output([compiler, "--print-resource-dir"], text=True).strip()
obj = "compat.o"
output = "libyunwinecompat.so"
subprocess.run([
    compiler, "--target=aarch64-linux-gnu", "-std=gnu11", "-march=armv8-a",
    "-mno-outline-atomics", "-fPIC", "-O2", "-Wall", "-Werror",
    "-fstack-protector-strong", "-D_FORTIFY_SOURCE=2", "-nostdinc",
    "-isystem", resource + "/include", "-isystem", "sysroot/usr/include/aarch64-linux-gnu",
    "-isystem", "sysroot/usr/include", "-c", "noexec.c", "-o", obj
], check=True)
crt = "sysroot/usr/lib/aarch64-linux-gnu/"
gcc = "sysroot/usr/lib/gcc/aarch64-linux-gnu/12/"
glibc = "sysroot/lib/aarch64-linux-gnu/"
subprocess.run([
    linker, "-shared", "-m", "aarch64elf", "--build-id=sha1", "--hash-style=both",
    "-z", "defs", "-z", "now", "-z", "relro", "-z", "noexecstack",
    "-soname", output, "-o", output, crt + "crti.o", gcc + "crtbeginS.o",
    obj, glibc + "libc.so.6", crt + "libc_nonshared.a", "--as-needed",
    glibc + "ld-linux-aarch64.so.1", gcc + "crtendS.o", crt + "crtn.o"
], check=True)
print(output, hashlib.sha256(Path(output).read_bytes()).hexdigest())

