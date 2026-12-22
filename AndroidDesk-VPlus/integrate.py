"""Assemble AndroidDesk's Gradle project with audited upstream source inputs."""
from pathlib import Path
import argparse,hashlib,shutil,subprocess,json
from apply_client import apply
ROOT=Path(__file__).resolve().parent
UPSTREAM='94bcac94ae43296cf80c3afc98af22ea224932d0'
AUDIO='b3f97c3bb7500ea7b1985aea568e5c7b40308d3b'
SKIP=shutil.ignore_patterns('.git','.gradle','.cxx','.kotlin','build','local.properties','google-services.json','*.jks','*.keystore','__pycache__')
from settings_port import REMOVED
def ignore(folder,names):
    return set(SKIP(folder,names))|{name+'.kt' for name in REMOVED}|set(names).intersection({'PcView.kt','AppView.kt','LimelightApplication.kt','activity_stream_settings.xml','atv_banner.png'})
def build(src,dst):
    if dst.exists() or src in dst.parents or ROOT in dst.parents:raise ValueError('Use a new build directory outside source inputs')
    if (src/'.git').exists() and subprocess.check_output(['git','-C',str(src),'rev-parse','HEAD']).decode().strip()!=UPSTREAM:raise ValueError(UPSTREAM)
    for path,digest in json.loads((ROOT/'sources.lock.json').read_bytes()).items():
        b=(src/path).read_bytes()
        if hashlib.sha256(b).hexdigest()!=digest and hashlib.sha256(b.replace(b'\r\n',b'\n')).hexdigest()!=digest:raise ValueError('source drift: '+path)
    shutil.copytree(ROOT/'product',dst,ignore=SKIP)
    for f in ('gradlew','gradlew.bat','LICENSE.txt','decoder-errata.txt'):shutil.copy2(src/f,dst/f)
    for module in ('gradle','usbip-backend','pyrowave-runtime','framegen','third-party/pyrowave'):
        shutil.copytree(src/module,dst/module,ignore=SKIP)
    # Product owns its manifests and launch components. Reuse complete functional source sets
    # (including the root, experimental and debug-only variants), not a built upstream app.
    for flavor in ('main','nonRoot','root','debug','test','testDebug','androidTest','legacyEasyTier'):
        base=src/'app/src'/flavor
        for path in base.iterdir():
            if path.name in SKIP(str(base),[path.name]):continue
            out=dst/'app/src'/flavor/path.name
            if path.is_dir():shutil.copytree(path,out,dirs_exist_ok=True,ignore=ignore)
            elif not out.exists():out.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(path,out)
    m=dst/'app/src/main'
    shutil.copyfile(ROOT/'desk_logo.xml',m/'res/drawable/desk_logo.xml')
    shutil.copyfile(dst/'LICENSE.txt',m/'assets/AndroidDesk-GPL.txt')
    shutil.copyfile(ROOT/'NOTICE.md',dst/'ANDROIDDESK.md')
    from dockguest_assets import prepare as prepare_guest
    from dock_linux import prepare as prepare_linux
    prepare_guest(m/'assets/dockguest')
    prepare_linux(m)
    apply(dst)
if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('upstream',type=Path)
    p.add_argument('destination',type=Path)
    a=p.parse_args()
    build(a.upstream.absolute(),a.destination.absolute())

