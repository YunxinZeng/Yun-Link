"""Interact with AndroidDesk nonRootDebug only. Never dump unrelated windows to disk."""
import os,subprocess,re,sys,time,xml.etree.ElementTree as ET
from pathlib import Path
PKG='dev.androiddesk.client.parity'
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'docs/requirements/device'
OUT.mkdir(parents=True,exist_ok=True)
def adb(*args,raw=False):
    data=subprocess.check_output(['adb','-t',os.environ['DESK_TRANSPORT'],*map(str,args)],timeout=25)
    return data if raw else data.decode('utf8','replace')
def shell(*args):return adb('shell',*args)
def foreground():
    focus=next((line for line in shell('dumpsys','window','windows').splitlines() if 'mCurrentFocus=' in line),'')
    if not focus:focus=next((line for line in shell('dumpsys','window').splitlines() if 'mCurrentFocus=' in line),'')
    assert PKG in focus, 'AndroidDesk test package not focused'
    assert not any(k in focus for k in ('StreamSettings','PcView','AppView','SettingsFragment'))
    return focus.split(PKG,1)[1].split('}')[0].strip()
def start():
    assert 'versionName=1.2.2-workspace.3' in shell('dumpsys','package',PKG)
    shell('am','start','--user','0','-W','-n',PKG+'/com.limelight.DeskHome')
    time.sleep(.55)
    return foreground()
def ui():
    foreground()
    res=adb('exec-out','uiautomator','dump','/dev/tty')
    tree=ET.fromstring(res[res.index('<?xml'):res.rindex('</hierarchy>')+12])
    nodes=[n.attrib for n in tree.iter('node') if n.get('package')==PKG]
    assert not any('preference_container' in n['resource-id'] or 'PreferenceRecyclerView' in n['class'] for n in nodes)
    return nodes
def show():
    for n in ui():
        s=n['text'] or n['content-desc']
        if s:print(s[:45],n['bounds'],n['checked'] if n['checkable']=='true' else '')
def tap(x,y):
    foreground()
    shell('input','tap',x,y)
    time.sleep(.34)
def key(k):
    foreground()
    shell('input','keyevent',k)
    time.sleep(.3)
def match(text,ns=None):
    return next((n for n in (ns or ui()) if text in (n['text'],n['content-desc'])),None)
def click(text,ns=None):
    n=match(text,ns)
    assert n,'missing '+text
    x,y,r,b=map(int,re.findall(r'\d+',n['bounds']))
    tap((x+r)//2,(y+b)//2)
def shot(name):
    assert foreground().endswith('DeskSettings')
    data=adb('exec-out','screencap','-p',raw=True)
    assert data.startswith(b'\x89PNG') and foreground().endswith('DeskSettings')
    (OUT/(name+'.png')).write_bytes(data)
def readprefs():
    doc=ET.fromstring(shell('run-as',PKG,'cat','shared_prefs/'+PKG+'_preferences.xml'))
    allow={'list_resolution','list_fps','checkbox_reverse_resolution','seekbar_bitrate_kbps','video_format','checkbox_enable_hdr','list_fec_mode','seekbar_fec_percentage','seekbar_resolutions_scale','checkbox_adaptive_bitrate','list_abr_mode','auto_adjust_bitrate','checkbox_enable_metered_bitrate','checkbox_clipboard_sync_text','checkbox_clipboard_sync_image','list_native_mouse_mode_preset','checkbox_touchscreen_trackpad','checkbox_enable_enhanced_touch','checkbox_enable_native_mouse_pointer'}
    return {n.get('name'):n.get('value') or n.text for n in doc if n.get('name') in allow}
if __name__=='__main__':
    print(start());click('串流质量与设置')
    print(foreground());ns=ui()
    for item in ['分辨率','帧率','码率','视频编码','主机渲染比例','前向纠错 FEC']:
        assert match(item,ns),item
    shot('quality')
    print('PASS AndroidDesk workspace')

