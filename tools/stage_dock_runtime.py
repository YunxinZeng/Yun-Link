"""Stage pinned Windows components without copying an installed user's data."""
import argparse
import hashlib
from pathlib import Path
import zipfile


# Windows-x64-Full asset from v1.3.2-dock.3-beta. The Android client, WPF,
# listener, scrcpy and its server are ALWAYS supplied by the current build.
RUNTIME_SHA256 = "e2456dc611851a660b606b93ef75865f8221ff366b0874e546272f8958841b67"
SCREEN = "Screen control miracast/"
SUPPORT = {
    SCREEN + name for name in (
        "LinkDesk.Mirror.exe", "LinkDesk.NR.dll", "NR/nvngx.dll_dlssnr.dll",
        "NR/OptiScaler-LICENSE.txt", "scrcpy-LICENSE.txt",
    )
}
SUPPORT.update({"licenses/LICENSE", "licenses/QRCoder-LICENSE.txt",
                "licenses/THIRD-PARTY-NOTICES.txt", "THIRD-PARTY-NOTICES.txt"})
REQUIRED = SUPPORT | {
    "Apple/iPhoneMirror.Core.dll", "Apple/iPhoneMirror.Driver.exe",
    "Apple/Wireless/iPhoneMirror.WirelessHost.exe",
    "Apple/Wireless/iPhoneMirror.AirPlayControl.dll",
    "Apple/tools/iUsbBridge.exe", "Apple/tools/iUsbBridge.runtime.json",
    "Apple/Frames/apple-device-frames.json",
}


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").digest()


def stage(bundle, out, verify):
    out = out.resolve(strict=True)
    with bundle.open("rb") as source:
        if hashlib.file_digest(source, "sha256").hexdigest() != RUNTIME_SHA256:
            raise ValueError("Expected the unmodified dock.3 Windows-x64-Full archive")
        with zipfile.ZipFile(source) as archive:
            plan = {}
            for entry in archive.infolist():
                rel = entry.filename.removeprefix("Yun Link/")
                if entry.is_dir() or not (rel.startswith("Apple/") or rel in SUPPORT or
                        (rel.startswith((SCREEN, "usb control/", "wireless control/"))
                         and rel.endswith(".cmd"))):
                    continue
                target = out / rel
                if not target.resolve().is_relative_to(out) or rel in plan:
                    raise ValueError(f"Invalid destination {rel}")
                expected = hashlib.sha256(archive.read(entry)).digest()
                if target.exists():
                    if not target.is_file() or digest(target) != expected:
                        raise ValueError(f"Conflicting file {rel}. Use a clean output directory.")
                elif verify:
                    raise FileNotFoundError(rel)
                plan[rel] = (entry, expected)
            if REQUIRED - plan.keys() or sum(r.startswith("Apple/") for r in plan) != 1584:
                raise ValueError("Incomplete Apple / projection runtime")
            # Inspect all conflicts before writing. A live panel must not see
            # the core before its dependencies are in place.
            for rel in sorted(plan, key=lambda r: r == "Apple/iPhoneMirror.Core.dll"):
                entry, expected = plan[rel]
                target = out / rel
                if not verify and not target.exists():
                    target.parent.mkdir(parents=True, exist_ok=True)
                    with target.open("xb") as stream:
                        stream.write(archive.read(entry))
                if digest(target) != expected:
                    raise ValueError(f"Copy verification failed for {rel}")
            print(f"Verified {len(plan)} runtime files including 1584 Apple files.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--verify", action="store_true", help="check only, never repair")
    args = parser.parse_args()
    stage(args.archive, args.output, args.verify)
