"""Integration test for the LinkDesk desktop and the authorized Android17 VM.
Send test clicks to the test player via SDL. Do not send global mouse/keyboard
events, write to the clipboard, change the installed app, or touch other devices.
The readback observer is in LinkDesk.FrameCheck.exe only (LINKDESK_TEST_FRAME=1).
"""
import argparse
import ctypes as c
import ctypes.wintypes as w
import json,os,re,subprocess as sp,time
from pathlib import Path
from PIL import Image  # read-only sampling of the actual SDL framebuffer
import xml.etree.ElementTree as ET

parser=argparse.ArgumentParser()
parser.add_argument('root',type=Path)
parser.add_argument('--serial',required=True)
parser.add_argument('--nr',action='store_true')
parser.add_argument('--start',type=int,default=10)
args=parser.parse_args()
root=args.root.absolute()
work=Path(os.getenv('LINKDESK_QA','U:/')).absolute()
work.mkdir(parents=True,exist_ok=True)
if not work.as_posix().isascii():raise ValueError('Set LINKDESK_QA to a short ASCII test folder')

actor=root/'Screen control miracast'
adb=root/'adb/adb.exe'
def call(*cmd):
    return sp.check_output([adb,'-s',args.serial,*cmd],timeout=17).decode('utf8','replace').strip()
def expect(condition,note):
    if not condition:raise RuntimeError(note)
    print("PASS",note,flush=True)
def home():
    status=call('shell','dumpsys','window')
    return any('mCurrentFocus=' in line and 'dev.androiddesk.client.parity/com.limelight.DeskHome' in line for line in status.splitlines())
def get_ui():
    # Rotation may temporarily yield a null root. Android's uiautomator can
    # exit successfully even then, leaving its previous XML file in place.
    # Require a fresh, acknowledged dump. A retry only observes the UI.
    out='/data/local/tmp/linkdesk-frame-ui.xml'
    failure='not captured'
    for attempt in range(4):
        if not home():raise RuntimeError("Not on LinkDesk home")
        try:
            result=call('shell','uiautomator','dump',out)
            if out in result and 'dumped to' in result and 'ERROR:' not in result:
                tree=ET.fromstring(call('shell','cat',out))
                if any(n.get('package')=='dev.androiddesk.client.parity' for n in tree.iter('node')):return tree
                failure='unexpected package'
            else:failure='dump not acknowledged'
        except (sp.SubprocessError,ET.ParseError):failure='capture interrupted'
        print('UI read retry',attempt+1,failure,flush=True)
        time.sleep(.32)
    raise RuntimeError('Could not acquire fresh Android UI: '+failure)
if not re.fullmatch('emulator-[0-9]+',args.serial) or call('emu','avd','name').splitlines()[0].strip()!='Android17':
    raise RuntimeError("Only the intended Android17 emulator is eligible")
expect(home(),'Android17 showing LinkDesk')
rotation=call('shell','wm','user-rotation')
if rotation!='free':raise RuntimeError('Unexpected initial rotation; preserving it')
catalog=json.loads((root/'Apple/Frames/apple-device-frames.json').read_bytes())
def option(asset,safe=False,off=False,follow=False):
    for base in catalog['frames']:
        for shade in base.get('colors',[]):
            if shade.get('assetId')==asset:
                d={**base,**shade}
                keys=('frameWidth','frameHeight','screenX','screenY','screenWidth','screenHeight')
                line='LD2 '+str(int(not off))+' '+str(int(safe))+' '+str(int(follow))+' '+' '.join(str(d[k]) for k in keys)+' '+asset
                return line+'\n'+base['id']+'\n'+shade['id']+'\n'
    raise RuntimeError('artwork not in catalog')
prefs=work/'frame-test.ini'
def set_profile(asset='iphone-17-pro',safe=False,off=False,follow=False):
    tmp=prefs.with_suffix('.new')
    tmp.write_bytes(option(asset,safe,off,follow).encode())
    tmp.replace(prefs)
    time.sleep(.95)
set_profile(off=True)
env=dict(os.environ,ADB=str(adb),SCRCPY_SERVER_PATH=str(actor/'linkdesk-server'),
         LINKDESK_FRAME_SETTINGS=str(prefs),LINKDESK_TEST_FRAME='1',LINKDESK_FRAME_TEST_DIR=work.as_posix())
env.pop('LINKDESK_NR',None)
(work/'frame-click').write_text('0 0 0',encoding='ascii')
(work/'zoom-request').write_text('0',encoding='ascii')
(work/'drag-request').write_text('0 0 0 0',encoding='ascii')
(work/'drag-result').write_text('',encoding='ascii')
title='LinkDesk-Frame-Check'
base=[actor/'LinkDesk.FrameCheck.exe','--serial='+args.serial,'--window-height=770','--window-x=-9900','--window-y=35',
    '--window-title='+title,'--keyboard=sdk','--prefer-text','--no-audio','--no-clipboard-autosync','--max-size=1600','--max-fps=60']
if args.nr:
    env['LINKDESK_NR']='1'
    base+=['--hwdec=disabled','--render-driver=direct3d11']
user=c.windll.user32
gdi=c.windll.gdi32
user.PostMessageW.argtypes=[w.HWND,w.UINT,w.WPARAM,w.LPARAM]
user.GetWindowRgn.argtypes=[w.HWND,w.HRGN]
gdi.CreateRectRgn.restype=w.HRGN
gdi.GetRgnBox.argtypes=[w.HRGN,c.POINTER(w.RECT)]
gdi.PtInRegion.argtypes=[w.HRGN,c.c_int,c.c_int]
gdi.DeleteObject.argtypes=[w.HANDLE]
def handles():
    found=[]
    @c.WINFUNCTYPE(w.BOOL,w.HWND,w.LPARAM)
    def each(hwnd,lp):
        pid=w.DWORD()
        user.GetWindowThreadProcessId(hwnd,c.byref(pid))
        if proc.pid==pid.value:
            t=c.create_unicode_buffer(240)
            user.GetWindowTextW(hwnd,t,len(t))
            if t.value.startswith(title):found.append(hwnd)
        return True
    user.EnumWindows(each,0)
    return found
def message(code,button=0,x=0,y=0):
    if proc.poll()!=None or handle not in handles():raise RuntimeError('lost dedicated mirror')
    if not user.PostMessageW(handle,code,button,int(x)|(int(y)<<16)):raise RuntimeError('message failed')
click_number=0
def tap(x,y):
    global click_number
    click_number+=1
    if not home():raise RuntimeError("lost test activity")
    temp=work/'frame-click.tmp'
    temp.write_text(f"{click_number} {x} {y}",encoding="ascii")
    temp.replace(work/'frame-click')
    time.sleep(1.05)
def region(active):
    rgn=gdi.CreateRectRgn(0,0,0,0)
    try:
        typ=user.GetWindowRgn(handle,rgn)
        rect=w.RECT()
        gdi.GetRgnBox(rgn,c.byref(rect))
        if active:
            expect(typ==3 and not gdi.PtInRegion(rgn,0,0) and gdi.PtInRegion(rgn,(rect.left+rect.right)//2,(rect.top+rect.bottom)//2),'rounded outer window region and opaque center')
        else:expect(typ==0,'regular window has no clipping region')
    finally:gdi.DeleteObject(rgn)
def zoom(direction):
    previous=w.RECT()
    if not user.GetClientRect(handle,c.byref(previous)):raise RuntimeError("window has no client area")
    temp=work/'zoom-request.new'
    temp.write_text(str(direction),encoding='ascii')
    temp.replace(work/'zoom-request')
    now=w.RECT()
    for _ in range(60):
        time.sleep(.08)
        if user.GetClientRect(handle,c.byref(now)) and (now.bottom-previous.bottom)*direction>10:break
    time.sleep(.25)
def take(n,name,active=True,*,fixed=True,safe=False,classic=False):
    i=args.start+n
    dest=work/('view-%d.txt'%i)
    if dest.exists():raise RuntimeError('Use a different --start value for this run')
    (work/'frame-request').write_text(str(i),encoding='ascii')
    for _ in range(110):
        if dest.exists() and dest.stat().st_size:break
        if proc.poll()!=None:raise RuntimeError('mirror exited')
        time.sleep(.08)
    record=[float(v) for v in dest.read_text().split()]
    ww,wh,cw,ch,x,y,w0,h0,pw,ph=record
    print(name,'window=%dx%d source=%dx%d viewport=(%d,%d %dx%d)'%(ww,wh,cw,ch,x,y,w0,h0),flush=True)
    expect(x>=0 and y>=0 and x+w0<=ww+1 and y+h0<=wh+1,'viewport contained by window')
    portrait=cw<ch
    if active and fixed:
        asset='iphone-8-plus' if classic else 'iphone-17-pro'
        keys=option(asset).splitlines()[0].split(' ')
        fw,fh,_,_,sw,sh=[int(k) for k in keys[4:10]]
        expect(abs(min(ww,wh)-max(ww,wh)*fw/fh)<2.5,'body remains at original model aspect')
        if not safe:
            expect(abs(min(w0,h0)-max(w0,h0)*sw/sh)<2.5,'viewport covers model opening')
            expect(abs(min(w0,h0)-min(ww,wh)*sw/fw)<2.5 and abs(max(w0,h0)-max(ww,wh)*sh/fh)<2.5,'no rectangular inset or padding')
    if not active or not fixed or safe:
        expect(abs(min(w0,h0)-max(w0,h0)*min(cw,ch)/max(cw,ch))<2,'preserved decoded screen ratio')
    if active and not safe and not classic:
        with Image.open(work/('render-%d.png'%i)) as image:
            def sample(u,v):
                return image.getpixel((int(u*pw/ww),int(v*ph/wh)))
            inset=.032*min(w0,h0)
            corners=[sample(cx,cy) for cx in (x+inset,x+w0-inset-1) for cy in (y+inset,y+h0-inset-1)]
            expect(all(p[3]==0 or max(p[:3])<80 for p in corners),'four bright Android corners are masked by the rounded frame')
            island=sample(x+w0/2,y+.035*h0) if portrait else sample(x+.035*w0,y+h0/2)
            expect(max(island[:3])<55 and island[3]>240,'Dynamic Island still covers the sensor region')
    region(active)
    return record
drag_seq=0
def drag(kind,dx,dy,framed=True):
    global drag_seq
    drag_seq+=1
    temp=work/'drag-new'
    temp.write_text(f'{drag_seq} {kind} {dx} {dy}',encoding='ascii')
    temp.replace(work/'drag-request')
    for _ in range(70):
        time.sleep(.08)
        try:result=(work/'drag-result').read_text().split()
        except OSError:continue
        if len(result)==6 and int(result[0])==drag_seq:break
    else:raise RuntimeError('no gesture response')
    _,ok,x,y,corners,center=map(int,result)
    action={1:'Alt+left',2:'right drag' if dx or dy else 'right click',3:'fast right drag',4:'focus loss'}[kind]
    expect(ok and x==dx and y==dy,f'{action} moved only the test window by {dx},{dy} (readback {x},{y})')
    if framed:
        expect(center and corners==4,f'center stays interactive and all four corners resize with locked aspect and fixed opposite point ({corners})')

def click_guide(r,check_drag=False):
    ww,wh,cw,ch,x,y,width,height,pw,ph=r
    tree=get_ui()
    target=next(n for n in tree.iter('node') if n.get('text')=='如何用电脑管理这台设备' and n.get('package')=='dev.androiddesk.client.parity')
    left,top,right,bottom=map(int,re.findall(r'\d+',target.get('bounds')))
    native=list(map(int,re.findall(r'\d+',call('shell','wm','size').splitlines()[-1])))[-2:]
    dw,dh=sorted(native,reverse=cw>ch)
    expect(0<=left<right<=dw and 0<=top<bottom<=dh,'guide target bounds')
    print('click', round(x+width*(left+right)/(2*dw)),round(y+height*(top+bottom)/(2*dh)),flush=True)
    tap(round(x+width*(left+right)/(2*dw)),round(y+height*(top+bottom)/(2*dh)))
    before=get_ui()
    expect(any(n.get('text')=='电脑管理文件与投屏' for n in before.iter('node')),'pointer through shell opens the intended Android guide')
    if check_drag:
        drag(2,58,33)
        drag(1,-58,-33)
        drag(3,-30,44)
        drag(4,30,-44)
        expect(any(n.get('text')=='电脑管理文件与投屏' for n in get_ui().iter('node')),'drag, fast release and focus loss did not trigger Android Back')
        drag(2,0,0)
        time.sleep(.5)
        expect(not any(n.get('text')=='电脑管理文件与投屏' for n in get_ui().iter('node')),'stationary right click closes Android guide')
    else:call('shell','input','keyevent','4')
    time.sleep(.6)
    expect(home(),'returned to same home')
(work/'frame-request').write_text('0',encoding='ascii')
proc=sp.Popen(base,cwd=actor,env=env,creationflags=sp.CREATE_NO_WINDOW,stdout=sp.PIPE,stderr=sp.STDOUT)
handle=None
try:
    for _ in range(140):
        candidates=handles()
        if len(candidates)==1:
            handle=candidates[0];break
        if proc.poll()!=None:break
        time.sleep(.1)
    expect(bool(handle),'one projection window')
    time.sleep(3.5 if args.nr else 1.0)
    original=take(0,'plain',False)
    drag(1,37,28,False)
    drag(2,-37,-28,False)
    set_profile()
    orange=take(1,'orange')
    expect(orange[2]<orange[3] and orange[4]>0,'portrait model applied live')
    tap(int(orange[0]/2),round(orange[5]+.035*orange[7]))
    expect(any(n.get('text')=='如何用电脑管理这台设备' for n in get_ui().iter('node')),'island leaves home intact')
    zoom(1)
    larger=take(7,'zoomed')
    expect(larger[1]>orange[1]+20,'Ctrl-wheel enlarged the projection')
    click_guide(larger,check_drag=True)
    zoom(-1)
    normal=take(8,'after-zoom')
    expect(abs(normal[1]-orange[1])<=4,'Ctrl-wheel resized back')

    set_profile('iphone-17-pro-deep-blue')
    blue=take(2,'blue')
    expect(blue[:8]==normal[:8],'recolor leaves input mapping intact')
    set_profile('iphone-17-pro-silver',True)
    safe=take(3,'safe',safe=True)
    expect(safe[5]>blue[5],'full display reserves space for island')
    call('shell','wm','user-rotation','lock','1')
    time.sleep(2.7)
    wide=take(4,'landscape',safe=True)
    expect(wide[2]>wide[3] and wide[0]>wide[1],'landscape resize')
    click_guide(wide)
    set_profile('iphone-17-pro')
    fixed=take(5,'landscape-orange')
    click_guide(fixed)
    set_profile(follow=True)
    follow_wide=take(10,'landscape-follow',fixed=False)
    expect(abs(follow_wide[1]-fixed[1])>=3,'bezel reflows around landscape screen')
    click_guide(follow_wide,check_drag=True)
    call('shell','wm','user-rotation','free')
    time.sleep(2.3)
    follow_tall=take(11,'portrait-follow',fixed=False)
    expect(abs(follow_tall[0]-orange[0])>=3,'bezel reflows around portrait screen')
    click_guide(follow_tall)
    set_profile('iphone-17-pro-silver',safe=True,follow=True)
    full_tall=take(12,'portrait-follow-clear',fixed=False,safe=True)
    expect(full_tall[5]>follow_tall[5],'clear edges also work with a variable bezel')
    set_profile()
    again=take(13,'default-restored')
    expect(abs(again[1]-orange[1])<=4 and abs(again[0]-orange[0])<=3,'back to stock frame after repeated switches')
    set_profile('iphone-8-plus')
    classic=take(9,'classic',classic=True)
    expect(classic[5]>orange[5],'classic model has a deeper top bezel')
    set_profile('iphone-17-pro',False,True)
    plain=take(6,'plain-restored',False)
    expect(abs(plain[1]-original[1])<=6,'window keeps its long edge')
    expect(proc.poll()==None and handles()==[handle],'same live process and window throughout')
    close_request=work/'drag-new'
    close_request.write_text(f'{drag_seq+1} 5 0 0',encoding='ascii')
    close_request.replace(work/'drag-request')
    expect(proc.wait(timeout=10)==0,'native Alt+F4 context closes only this test projection')
finally:
    if rotation=='free' and call('shell','wm','user-rotation')!='free':call('shell','wm','user-rotation','free')
    if handle and proc.poll()==None and handle in handles():message(0x10)
    try:logs=proc.communicate(timeout=10)[0]
    except sp.TimeoutExpired:proc.terminate();logs=proc.communicate()[0]
    for line in logs.decode('utf8','replace').splitlines():
        if any(k in line for k in ('LinkDesk frame','LinkDesk NR','Video decoding','Texture','Renderer:','WARN: LinkDesk','ERROR:','touch [id=','Test resize')):print(line[:140])
    print('exit',proc.returncode)
expect(proc.returncode==0,'clean shutdown')
