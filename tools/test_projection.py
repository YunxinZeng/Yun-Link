"""Per-window projection test for an isolated, headless Android17-Lab AVD.
The user's interactive desktop, physical devices and clipboard are never targeted."""
import ctypes as c, ctypes.wintypes as w
import os,sys,time,subprocess as sp,re,xml.etree.ElementTree as ET
from pathlib import Path
root=Path(sys.argv[1]).absolute()
serial=sys.argv[2]
fixture="--fixture" in sys.argv
extra='--nr' in sys.argv
media=root/'Screen control miracast'
adb=root/'adb/adb.exe'
assert re.fullmatch(r'emulator-\d+',serial)
def call(*args):
    return sp.check_output([adb,'-s',serial,*args],timeout=15)
def ui():
    call('shell','uiautomator','dump','/data/local/tmp/linkdesk-check.xml')
    return ET.fromstring(call('shell','cat','/data/local/tmp/linkdesk-check.xml'))
def find(pred):
    return next(n for n in ui().iter('node') if n.get('package')=='dev.androiddesk.client.parity' and pred(n))
def tap(node):
    l,t,r,b=map(int,re.findall(r'\d+',node.get('bounds')))
    call('shell','input','tap',str((l+r)//2),str((t+b)//2))
def edit():
    return find(lambda n:n.get('class')=='android.widget.EditText')
assert call('emu','avd','name').strip().startswith(b'Android17-Lab')
app='dev.androiddesk.client.parity/com.limelight.DeskHome'
call('shell','am','start','-S','-W','-n',app)
time.sleep(.65)
tap(find(lambda n:n.get('text')=='共享剪贴板' and n.get('clickable')=='true'))
tap(edit())
time.sleep(.25)
u=c.windll.user32
u.PostMessageW.argtypes=[w.HWND,w.UINT,w.WPARAM,w.LPARAM]
title='LinkDesk-Test-Lab' if fixture else 'LinkDesk-Test-'+str(os.getpid())
env=dict(os.environ,ADB=str(adb),SCRCPY_SERVER_PATH=str(media/'linkdesk-server'))
args=['-s',serial,'--keyboard=sdk','--prefer-text','--no-audio','--no-clipboard-autosync',
      '--max-size=1024','--max-fps=60','--window-x=-12000','--window-y=58','--window-height=420','--window-title='+title]
if extra:
    env['LINKDESK_NR']='1'
    args+=['--hwdec=disabled','--render-driver=direct3d11']
exe=media/('LinkDesk.SdlCheck.exe' if fixture else 'LinkDesk.Mirror.exe' if extra else 'scrcpy.exe')
p=sp.Popen([exe,*args],cwd=media,env=env,creationflags=sp.CREATE_NO_WINDOW,
           stdout=sp.PIPE,stderr=sp.STDOUT)
target=None
def windows():
    found=[]
    @c.WINFUNCTYPE(w.BOOL,w.HWND,w.LPARAM)
    def each(hwnd,lp):
        pid=w.DWORD()
        u.GetWindowThreadProcessId(hwnd,c.byref(pid))
        if p.pid==pid.value:
            s=c.create_unicode_buffer(300)
            u.GetWindowTextW(hwnd,s,len(s))
            if s.value.startswith(title):found.append((hwnd,s.value))
        return True
    u.EnumWindows(each,0)
    return found
def post(msg,wp,lp):
    if p.poll()!=None or not any(x[0]==target for x in windows()):raise RuntimeError('lost test window')
    if not u.PostMessageW(target,msg,wp,lp):raise RuntimeError('message rejected')
def text(s):
    raw=s.encode('utf-16le')
    for k in range(0,len(raw),2):post(0x102,int.from_bytes(raw[k:k+2],'little'),1)
def verify(expected):
    time.sleep(.45)
    result=edit()
    assert result.get('text')==expected,repr(result.get('text')[:100])
    print('PASS full edit match',len(expected),'characters',flush=True)
try:
    for _ in range(160):
        found=windows()
        if found and (not extra or 'NR' in found[0][1]):
            target=found[0][0];break
        if p.poll()!=None:break
        time.sleep(.1)
    if not target:raise RuntimeError('no projected frame')
    print('window',windows()[0][1].replace(title,'projection'),flush=True)
    time.sleep(.85)
    sample='直接输入 Desk+57，测试 Input_X!'
    if fixture:
        print('Testing via SDL fixture')
        verify(sample[:-1]+'12345')
    else:
        print('foreground',u.GetForegroundWindow()==target,flush=True)
        if u.GetForegroundWindow()==target:
            text(sample)
            time.sleep(1.3)
            verify(sample)
            post(0x100,8,0x000e0001);post(0x101,8,0xc00e0001)
            verify(sample[:-1])
            text('12345')
            verify(sample[:-1]+'12345')
        else:
            print('SKIP input: foreground unavailable; testing playback and close')
            time.sleep(2)
    if extra:assert ' · NR ' in windows()[0][1]
finally:
    print('before close rc',p.poll(),flush=True)
    if target and p.poll()==None and windows():post(0x10,0,0)
    try:log=p.communicate(timeout=12)[0]
    except sp.TimeoutExpired:p.terminate();log=p.communicate()[0]
    for s in log.decode('utf8','replace').splitlines():
        if any(x in s for x in ('LinkDesk NR','ERROR:','WARNING:','Texture','Renderer','Video decoding:','clipboard','[server] WARN','[server] ERROR','Could not')):print(s[:150])
    print('exit',p.returncode)
assert p.returncode==0
