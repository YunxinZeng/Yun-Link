# SPDX-License-Identifier: GPL-3.0-only
"""Prepare Yun Link's offline x86 emulator, unmodified firmware and Linux live CD.

Called by integrate.py, or run directly with the destination assets/dockguest
directory. Already verified files are accepted offline. No npm install or archive
extraction to disk. A checksum mismatch aborts rather than replacing local edits.
"""
from __future__ import annotations

import argparse
import hashlib
import io
import tarfile
import tempfile
import urllib.request
from pathlib import Path

NPM = "https://registry.npmjs.org/v86/-/v86-0.5.494.tgz"
ARCHIVE_SHA = "dca62ce13eed80cb3733251103c3770d3ef6e778bdff73cde429b885efef95d4"
BIOS = "https://raw.githubusercontent.com/copy/v86/3d290f2fcdde31e41a70374fc87fc6ba19bc6849/bios/"
ISO = (
    "https://i.copy.sh/TinyCore-11.0.iso",
    "https://distro.ibiblio.org/tinycorelinux/11.x/x86/archive/11.0/TinyCore-11.0.iso",
)
DIGESTS = {
    "libv86.js": "512855811e6888bc85dbd3d7a3b0b54f28232d9eb0ec7252bd9f01cc60691d04",
    "v86.wasm": "89743e8a7cceb91f8a702b0bd84b975711e7feacff7803f577cde3cb4087502a",
    "v86-fallback.wasm": "bf0ad6785498c743803117ac2d2f780d1d193afe98627e353cc91a9ac736bfd2",
    "seabios.bin": "73e3f359102e3a9982c35fce98eb7cd08f18303ac7f1ba6ebfbe6cdc1c244d98",
    "vgabios.bin": "a4bc0d80cc3ca028c73dafa8fee396b8d054ce87ebd8abfbd31b06b437607880",
    "tiny.iso": "778fc3788d9df3de72970827968b2b195aca827401db6f6f9cbdb737d4300bda",
}


def _check(name, data, digest):
    if hashlib.sha256(data).hexdigest() != digest:
        raise ValueError(f"SHA-256 mismatch for {name}")
    return data


def _download(urls, digest):
    failures = []
    for url in urls:
        try:
            with urllib.request.urlopen(url, timeout=80) as response:
                if not response.url.startswith("https://"):
                    raise ValueError("Not HTTPS")
                return _check(url, response.read(24 << 20), digest)
        except (OSError, ValueError) as exc:
            failures.append(f"{url}: {exc}")
    raise RuntimeError("Guest dependency unavailable. " + " / ".join(failures))


def prepare(folder: Path):
    folder.mkdir(exist_ok=True, parents=True)
    archive = None
    for name, digest in DIGESTS.items():
        dst = folder / name
        if dst.exists():
            _check(dst, dst.read_bytes(), digest)
            continue
        if name.endswith((".js", ".wasm")):
            if archive is None:
                archive = _download([NPM], ARCHIVE_SHA)
            with tarfile.open(fileobj=io.BytesIO(archive), mode="r:gz") as npm:
                member = npm.getmember("package/build/" + name)
                if not member.isfile() or member.size > 3 << 20:
                    raise ValueError(f"Unexpected v86 entry {name}")
                with npm.extractfile(member) as src:
                    data = _check(name, src.read(), digest)
        else:
            data = _download(ISO if name == "tiny.iso" else [BIOS + name], digest)
        with tempfile.NamedTemporaryFile(dir=folder, delete=False) as tmp:
            tmp.write(data)
        Path(tmp.name).replace(dst)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path, nargs="?",
                        default=Path(__file__).parent / "product/app/src/main/assets/dockguest")
    prepare(parser.parse_args().directory)
