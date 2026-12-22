# SPDX-License-Identifier: GPL-3.0-only
"""Rebuild a symlink-free X11 tools delta for Yun Link dock20.
Run with Python 3.11+. The only inputs are the x11tools.lock.json file and their
SHA-256-pinned public downloads. The generated ZIP merges into the Linux root.
"""
import gzip
import hashlib
import io
import json
import os
from pathlib import Path
import tarfile
from urllib.request import urlopen
import zipfile

os.chdir(Path(__file__).resolve().parent)
cache = Path("cache")
cache.mkdir(exist_ok=True)

def digest(b):
    return hashlib.sha256(b).hexdigest()

def deb_payload(data):
    stream=io.BytesIO(data)
    if stream.read(8) != b"!<arch>\n":
        raise ValueError("Malformed deb")
    while h:=stream.read(60):
        size=int(h[48:58])
        member=stream.read(size)
        if h.startswith(b"data.tar.xz"):
            return member
        stream.read(size%2)
    raise ValueError("Missing deb data")

def unpack(lock):
    for name,url,expected in json.loads(Path(lock).read_bytes()):
        f=cache/name
        if f.is_file():
            raw=f.read_bytes()
        else:
            with urlopen(url,timeout=90) as r:
                raw=r.read(8<<20)
        if digest(raw)!=expected:
            raise ValueError("SHA-256 mismatch: "+name)
        if not f.exists():
            f.write_bytes(raw)
        payload=gzip.decompress(raw) if name.endswith(".apk") else deb_payload(raw)
        with tarfile.open(mode="r:*",fileobj=io.BytesIO(payload),ignore_zeros=True) as t:
            for item in t:
                if item.isfile():
                    yield item.name.removeprefix("./"),t.extractfile(item).read()

out={}
a={
 "usr/bin/xdotool":"usr/bin/xdotool",
 "usr/bin/xwininfo":"usr/bin/xwininfo",
 "usr/bin/xprop":"usr/bin/xprop",
 "usr/lib/libxdo.so.4":"usr/lib/libxdo.so.4",
 "usr/lib/libxkbcommon.so.0.12.2":"usr/lib/libxkbcommon.so.0"
}
for name,b in unpack("x11tools.lock.json"):
    if name in a:out[a.pop(name)]=b
if a:raise ValueError(a)
records=[]
with zipfile.ZipFile("x11tools.zip","w") as z:
    for name,data in sorted(out.items()):
        mode=0o700 if "/bin/" in name else 0o600
        info=zipfile.ZipInfo(name,(2026,1,1,0,0,0))
        info.create_system=3
        info.external_attr=(0o100000|mode)<<16
        z.writestr(info,data,compress_type=zipfile.ZIP_DEFLATED,compresslevel=6)
        records.append(dict(path=name,mode=oct(mode),bytes=len(data),sha256=digest(data)))
with zipfile.ZipFile("x11tools.zip") as z:
    assert not z.testzip() and all(z.read(k)==v for k,v in out.items())
Path("x11tools-files.json").write_text(json.dumps(records,indent=2)+"\n",encoding="utf8")
Path("x11tools-paths.txt").write_text("\n".join(sorted(out))+"\n",encoding="utf8")
print("entries",len(out),"extracted",sum(len(b) for b in out.values()),"zip",Path("x11tools.zip").stat().st_size)
print("sha256",digest(Path("x11tools.zip").read_bytes()))


