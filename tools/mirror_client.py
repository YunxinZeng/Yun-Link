"""Build the LinkDesk scrcpy player for device artwork and optional DLSS-NR.
Uses the matching staged upstream DLLs. Original signed/downloaded files stay intact.
"""
from pathlib import Path as P
import re,os,tarfile,shutil,subprocess,hashlib
from build_mirror import verify,patch,command,MOD

def client(src,work,out,deps):
    zig=deps/'compiler/ziglang/zig.exe'
    for name,digest in [('ffmpeg','8c3850283eb25fa026482078a04051e0be17347b09ef81a0849bec15a96e002e'),
                        ('libusb','2ae28adb0bb9558c86135c4e1c11b320b0805461e207a64a6e520a114094bf07'),
                        ('sdl','c4b08b950bd29d83caae0ab8d884298d27046a9d30700fb42841c50992665c90')]:
        archive=deps/(name+'.tar')
        verify(archive,digest)
        with tarfile.open(archive) as z:
            for m in z:
                if m.isfile() and m.name.endswith('.h') and (name!='sdl' or '/include/' in m.name):
                    z.extract(m,work,filter='data')
    (work/'libusb-1.0').mkdir()
    shutil.copyfile(work/'libusb-1.0.30/libusb/libusb.h', work/'libusb-1.0/libusb.h')
    ff=work/'ffmpeg-9.0.2'
    (ff/'libavutil/avconfig.h').write_text('#define AV_HAVE_BIGENDIAN 0\n#define AV_HAVE_FAST_UNALIGNED 1\n')
    (work/'config.h').write_text('''#pragma once
#define SCRCPY_VERSION "5.0.1"
#define PREFIX "."
#define PORTABLE 1
#define HAVE_USB 1
#define HAVE_D3D11VA 1
#define DEFAULT_LOCAL_PORT_RANGE_FIRST 27183
#define DEFAULT_LOCAL_PORT_RANGE_LAST 27199
#define HAVE_STRDUP 1


''')
    app=src/'app'
    manifest=(app/'meson.build').read_text()
    sources=re.findall("'(src/[a-zA-Z0-9_/]+[.]c)'",manifest[:manifest.index("cc = meson.")])
    sources=[s for s in sources if not any(x in s for x in ('/unix/','v4l2','vaapi','videotoolbox'))]
    from frame_client import attach
    attach(app,sources)
    # Only the optional NR stage touches the SDL software-frame import.
    impl=app/'src/interop/interop_software.c'
    shutil.copyfile(MOD/'nr_client.h',impl.parent/'nr_client.h')
    patch(impl,'#include "interop_software.h"','#include "interop_software.h"\n#include "nr_client.h"')
    patch(impl,'    struct sc_size size = {frame->width, frame->height};',
          '''    struct sc_size size = {frame->width, frame->height};
    if (linkdesk_nr_import(interop, sw->renderer, frame)) return true;''')
    patch(impl,'sc_interop_software_destroy(struct sc_interop *interop) {',
          'sc_interop_software_destroy(struct sc_interop *interop) {\n    linkdesk_nr_close();')
    # Optional test-only build exercises real SDL -> scrcpy events with no global
    # keyboard simulation. The normal executable never contains this fixture.
    fixture=os.environ.get('LINKDESK_TEST_SDL')=='1'
    if fixture:
        target=app/'src/screen.c'
        old='            bool ok = sc_screen_update_frame(screen);'
        extra="""
            static int sent;
            if (ok && !sent++ && SDL_strncmp(SDL_GetWindowTitle(screen->window),"LinkDesk-Test-Lab",17) == 0) {
                SDL_Event commit = {.type = SDL_EVENT_TEXT_INPUT};
                commit.text.windowID = SDL_GetWindowID(screen->window);
                commit.text.text = "直接输入 Desk+57，测试 Input_X!";
                SDL_PushEvent(&commit);
                SDL_Event del = {.type = SDL_EVENT_KEY_DOWN};
                del.key.windowID = commit.text.windowID;
                del.key.scancode = SDL_SCANCODE_BACKSPACE;del.key.key = SDLK_BACKSPACE;
                SDL_PushEvent(&del);del.type=SDL_EVENT_KEY_UP;SDL_PushEvent(&del);
                commit.text.text = "12345";
                SDL_PushEvent(&commit);
            }"""
        patch(target,old,old+extra)
    check=os.environ.get('LINKDESK_TEST_FRAME')=='1'
    if check:
        gestures=P(__file__).with_name('phone_frame_gestures.h')
        with (app/'src/phone_frame.c').open('a',encoding='utf8') as unit:
            unit.write('\n'+gestures.read_text('utf8'))
        observer=app/'src/phone_frame_capture.h'
        shutil.copyfile(P(__file__).with_name('phone_frame_capture.h'),observer)
        patch(app/'src/screen.c','#define DISPLAY_MARGINS 96','#include "phone_frame_capture.h"\n#define DISPLAY_MARGINS 96')
        patch(app/'src/screen.c','if (ld_frame_tick(screen,event)) sc_screen_render(screen,true);',
              'ld_frame_tick(screen,event); ld_test_gestures(screen); ld_test_resize(screen); if(screen->window_shown) sc_screen_render(screen,true);')
        patch(app/'src/screen.c','    ld_frame_paint(screen);','    ld_frame_paint(screen);\n    ld_test_readback(screen);')
    # Generate matching import libraries from the actual x64 exports.
    vc=next(P(os.environ['ProgramFiles(x86)']).glob('Microsoft Visual Studio/*/*/VC/Tools/MSVC/*/bin/Hostx64/x64'),None)
    if not vc: vc=next(P(os.environ['ProgramFiles']).glob('Microsoft Visual Studio/*/*/VC/Tools/MSVC/*/bin/Hostx64/x64'))
    libs=[]
    for name in ('avcodec-63','avformat-63','avutil-61','swresample-7','SDL3','libusb-1.0'):
        dll=out/(name+'.dll')
        exports=subprocess.check_output([str(vc/'dumpbin.exe'),'/exports',str(dll)]).decode('ascii','ignore')
        names=re.findall(r'^\s+\d+\s+\w+\s+[0-9A-Fa-f]{8}\s+([A-Za-z_0-9]+)',exports,re.M)
        if len(names)<10: raise ValueError('incomplete exports '+name)
        (work/(name+'.def')).write_text('LIBRARY '+dll.name+'\nEXPORTS\n'+'\n'.join(names)+'\n')
        command(vc/'lib.exe','/nologo','/machine:x64','/def:'+name+'.def','/out:'+name+'.lib',cwd=work)
        libs.append(work/(name+'.lib'))
    os.environ['ZIG_GLOBAL_CACHE_DIR']=str(deps/'zig-cache')
    command(zig,'cc','-target','x86_64-windows-gnu','-std=gnu11','-Os','-s','-DNDEBUG',
            '-Wno-macro-redefined','-D_WIN32_WINNT=0x0A00','-DWINVER=0x0A00','-DHAVE_CONFIG_H',
            '-I',work,'-I',app/'src','-I',ff,'-I',work/'libusb-1.0.30/libusb',
            '-I',work/'SDL-release-3.4.18/include',*sources,*libs,'-lws2_32','-lshell32','-luser32','-lgdi32','-lcomctl32',
            '-o',work/'LinkDesk.Mirror.exe',cwd=app)
    output=out/('LinkDesk.FrameCheck.exe' if check else 'LinkDesk.SdlCheck.exe' if fixture else 'LinkDesk.Mirror.exe')
    shutil.copyfile(work/'LinkDesk.Mirror.exe',output)
    print(output.name,hashlib.sha256(output.read_bytes()).hexdigest())
