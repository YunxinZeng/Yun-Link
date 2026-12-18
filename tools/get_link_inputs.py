"""Get only the pinned build inputs, outside the checkout. No Apple credentials,
device profiles, drivers, app installers or NVIDIA model downloads.
"""
import argparse,hashlib,json,subprocess,concurrent.futures
from pathlib import Path
from urllib.parse import quote
from build_mirror import HASH as SCRCPY_SHA

def fetch(task):
    dest,url,digest=task
    dest.parent.mkdir(parents=True,exist_ok=True)
    if not dest.exists():
        partial=dest.with_suffix(dest.suffix+'.downloading')
        subprocess.run(['curl.exe','--fail','--location','--silent','--show-error','--retry','3',
                        '--proto','=https','--proto-redir','=https','--max-time','300','-o',partial,url],check=True)
        if hashlib.sha256(partial.read_bytes()).hexdigest()!=digest:
            raise ValueError('SHA256 mismatch '+dest.name)
        partial.rename(dest)
    if hashlib.sha256(dest.read_bytes()).hexdigest()!=digest:
        raise ValueError('unexpected local file '+dest.name)

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('work',type=Path)
    parser.add_argument('--ios',action='store_true',help='use only for local device-frame display under the corresponding license')
    parser.add_argument('--client',action='store_true',help='add headers for the optional renderer')
    options=parser.parse_args()
    work=options.work.absolute()
    jobs=[(work/'scrcpy.zip','https://codeload.github.com/Genymobile/scrcpy/zip/refs/tags/v5.0.1',SCRCPY_SHA)]
    if options.client:
        jobs.extend([
            (work/'ffmpeg.tar','https://ffmpeg.org/releases/ffmpeg-9.0.2.tar.xz','8c3850283eb25fa026482078a04051e0be17347b09ef81a0849bec15a96e002e'),
            (work/'libusb.tar','https://codeload.github.com/libusb/libusb/tar.gz/refs/tags/v1.0.30','2ae28adb0bb9558c86135c4e1c11b320b0805461e207a64a6e520a114094bf07'),
            (work/'sdl.tar','https://codeload.github.com/libsdl-org/SDL/tar.gz/refs/tags/release-3.4.18','c4b08b950bd29d83caae0ab8d884298d27046a9d30700fb42841c50992665c90')])
        if not (work/'compiler/ziglang/zig.exe').exists():
            subprocess.run(['py','-3','-m','pip','install','--target',work/'compiler','ziglang==0.14.1'],check=True)
    if options.ios:
        lock=json.loads(Path(__file__).with_name('apple-frames.lock.json').read_bytes())
        prefix='https://raw.githubusercontent.com/RayrenSX/iPhoneMirror/'+lock['revision']+'/'
        for group in ('frames','licenses'):
            jobs.extend((work/'iphone-source'/path,prefix+quote(path),digest) for path,digest in lock[group].items())
    with concurrent.futures.ThreadPoolExecutor(max_workers=5) as pool:
        list(pool.map(fetch,jobs))
    print('Verified',len(jobs),'pinned inputs.')
if __name__=='__main__':
    main()
