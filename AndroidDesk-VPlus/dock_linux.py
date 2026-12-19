"""Build the offline ARM64 Alpine desktop payload. No device or root privileges needed."""
from pathlib import Path, PurePosixPath
import argparse, concurrent.futures, gzip, hashlib, io, json, subprocess, tarfile, tempfile, urllib.request, zipfile

LOCK = Path(__file__).with_suffix(".lock.json")


def prepare(main, cache=None):
    main = Path(main)
    with tempfile.TemporaryDirectory(dir=main.parent) as temp:
        cache = Path(cache or temp)
        cache.mkdir(exist_ok=True, parents=True)

        def fetch(spec):
            name, url, sha = spec
            path = cache / name
            if not path.exists():
                with urllib.request.urlopen(url, timeout=180) as response:
                    data = response.read()
                if hashlib.sha256(data).hexdigest() != sha:
                    raise ValueError(name)
                path.write_bytes(data)
            if hashlib.sha256(path.read_bytes()).hexdigest() != sha:
                raise ValueError("Checksum failed: " + name)
            return path

        with concurrent.futures.ThreadPoolExecutor(8) as pool:
            files = list(pool.map(fetch, json.loads(LOCK.read_bytes())))
        out = main / "assets/dock"
        lib = main / "jniLibs/arm64-v8a"
        for dest in (out, lib):
            dest.mkdir(exist_ok=True, parents=True)
        bins = {"proot":"libyunproot.so", "loader":"libyunloader.so",
                "libtalloc.so.2.5.0":"libtalloc.so", "libandroid-shmem.so":"libandroid-shmem.so"}
        links, entries = {}, {}
        # Resolve each archive path in memory, including case-sensitive Linux aliases.
        # Never extract guest links to the host filesystem.
        for path in files:
            if path.suffix == ".deb":
                data = subprocess.check_output(["tar", "-xOf", str(path), "data.tar.xz"])
                with tarfile.open(fileobj=io.BytesIO(data)) as ar:
                    for item in ar:
                        name = PurePosixPath(item.name).name
                        if item.isfile() and name in bins:
                            (lib / bins[name]).write_bytes(ar.extractfile(item).read())
                continue
            if path.name == "novnc-src.tgz":
                with tarfile.open(path) as ar:
                    for item in ar:
                        name = item.name.partition("/")[2]
                        if not item.isfile() or ".." in PurePosixPath(name).parts:
                            continue
                        if name.startswith(("core/", "vendor/", "docs/LICENSE")) or name in ("AUTHORS","LICENSE.txt"):
                            target = out / "novnc" / name
                            target.parent.mkdir(exist_ok=True, parents=True)
                            target.write_bytes(ar.extractfile(item).read())
                continue
            with tarfile.open(fileobj=io.BytesIO(gzip.decompress(path.read_bytes())),
                              mode="r:", ignore_zeros=True) as ar:
                for item in ar:
                    name = item.name.removeprefix("./")
                    if not name or name.startswith((".", "/")) or ".." in PurePosixPath(name).parts:
                        continue
                    if item.issym():
                        entries.pop(name, None)
                        links[name] = item.linkname
                    elif item.islnk():
                        entries.pop(name, None)
                        links[name] = "/" + item.linkname.removeprefix("./")
                    elif item.isfile():
                        links.pop(name, None)
                        entries[name] = (item.mode & 0o111, ar.extractfile(item).read())
        if not all((lib / f).is_file() for f in bins.values()):
            raise ValueError("Missing PRoot dependencies")
        # libtalloc has a versioned SONAME. LD_PRELOAD resolves it without modifying ELF files.
        with zipfile.ZipFile(out / "alpine.zip", "w", zipfile.ZIP_DEFLATED, compresslevel=3) as z:
            for name, (executable, data) in sorted(entries.items()):
                z.writestr(("x/" if executable else "f/") + name, data)
            z.writestr("links", json.dumps(links, sort_keys=True))
        # Android WebView can leave WebCodecs probing pending. Keep the noVNC
        # capability probe and bound it to avoid blocking the entire module graph.
        browser = out / "novnc/core/util/browser.js"
        source = browser.read_text(encoding="utf8")
        probe = "await _checkWebCodecsH264DecodeSupport();"
        assert source.count(probe) == 1
        browser.write_text(source.replace(probe, "await Promise.race([_checkWebCodecsH264DecodeSupport().catch(() => false), new Promise(resolve => setTimeout(() => resolve(false), 1600))]);"), encoding="utf8", newline="\n")
        (out / "sources.json").write_bytes(LOCK.read_bytes())


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("main", type=Path)
    ap.add_argument("--cache", type=Path)
    opts = ap.parse_args()
    prepare(opts.main, opts.cache)

