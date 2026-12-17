"""LocalTest WPF → LAN → AndroidDesk parity. No QR strings, certificates or screenshots in results.
Use only for the test package on a user-authorized device. Only patch known test preferences,
restore their original values on exit. No modification of system settings, other packages or services.
"""
import sys, os, re, time, subprocess as sp, hashlib, json, pathlib, xml.etree.ElementTree as ET
from pathlib import Path
sys.path.insert(0,str(Path(__file__).parent))
from desk_device import foreground, shell, adb, ui, tap
app='dev.androiddesk.client.parity'
folder=Path(sys.argv[1]).resolve()
out=folder.parent
host=sys.argv[2]
transport=int(os.environ['DESK_TRANSPORT'])
format=sys.argv[3] if len(sys.argv)>3 else 'neverh265'
assert format in ('auto','neverh265','forceh265','forceav1')
log=folder/'core-lab.log'
pref='shared_prefs/'+app+'_preferences.xml'
binary=folder/'安卓设备管理面板.exe'
def select_primary(retry=2):
    focus=shell('dumpsys','window')
    if not any('mCurrentFocus=' in x and 'com.zui.resolver/com.zui.smart.ListUserActivity' in x for x in focus.splitlines()):return
    text=adb('exec-out','uiautomator','dump','/dev/tty')
    nodes=ET.fromstring(text[text.index('<?xml'):text.rindex('</hierarchy>')+12])
    choices=[x for x in nodes.iter('node') if x.get('resource-id')=='com.zui.resolver:id/name']
    if not choices and retry>0:
        time.sleep(.55)
        return select_primary(retry-1)
    assert len(choices)==4 and all(x.get('text')=='AndroidDesk' for x in choices)
    x,y,r,b=map(int,re.findall(r'\d+',choices[0].get('bounds')))
    assert any('mCurrentFocus=' in x and 'com.zui.resolver/com.zui.smart.ListUserActivity' in x for x in shell('dumpsys','window').splitlines())
    shell('input','tap',(x+r)//2,y-39)
    time.sleep(1.2)
def read():
    return adb('exec-out','run-as',app,'cat',pref,raw=True)
def adjust(original,values):
    for name,value in values.items():
        pattern=rb'(<(?:boolean|int|string) name="'+name.encode()+rb'"(?: value="|>))([a-zA-Z0-9]+)'
        original,n=re.subn(pattern,lambda m:m[1]+value.encode(),original)
        if n!=1:raise ValueError('unexpected preference '+name)
    return original
def save(data):
    ET.fromstring(data)
    r=sp.run(['adb','-t',str(transport),'shell','-T','run-as',app,'sh','-c',
        "'umask 077; cat > "+pref+".core-test && mv "+pref+".core-test "+pref+"'"],input=data,timeout=12)
    assert r.returncode==0 and read()==data
def report():
    if not log.exists():return []
    return log.read_text(encoding='utf-8-sig').splitlines()[offset:]
def collect(pid):
    raw=adb('logcat','--pid='+pid,'-d','-s','DeskLink:I','*:S')
    return [x for x in raw.splitlines() if 'DeskLink' in x and any(t in x for t in ['settings=','output=','rendered=','decoder ','link ','format='])]
assert 'versionName=1.2.2-core.1' in shell('dumpsys','package',app)
assert 'showing=true' not in shell('dumpsys','window','policy')
assert 'TB324ZC' in shell('getprop','ro.product.model')
assert '192.168.' in host and re.fullmatch(r'192\.168\.\d+\.\d+',host)
shell('am','force-stop','--user','0',app)
before=read()
target={'list_resolution':'3440x1440','list_fps':'165','seekbar_bitrate_kbps':'85000',
        'auto_adjust_bitrate':'false','checkbox_reverse_resolution':'false','video_format':format,
        'checkbox_enable_hdr':'false','checkbox_adaptive_bitrate':'false'}
old={x.attrib['name']:x.attrib.get('value',x.text) for x in ET.fromstring(before) if x.attrib.get('name') in target}
assert old.keys()==target.keys()
offset=len(log.read_text(encoding='utf-8-sig').splitlines()) if log.exists() else 0
p=None
try:
    save(adjust(before,target))
    print('test configuration',target,flush=True)
    shell('am','start','-W','--user','0','-n',app+'/dev.androiddesk.client.MainActivity')
    time.sleep(.55)
    select_primary()
    assert 'MainActivity' in foreground()
    p=sp.Popen([str(binary),'--verify-core',host,str(transport)],cwd=folder,
               creationflags=sp.CREATE_NO_WINDOW)
    for _ in range(135):
        if p.poll()!=None or any('invited' in line for line in report()):break
        time.sleep(.18)
    print('startup',report(),flush=True)
    time.sleep(1)
    nodes=[]
    for attempt in range(5):
        select_primary()
        try:
            assert p.poll()==None and 'MainActivity' in foreground()
            nodes=ui()
            if any(n['text']=='开始串流' for n in nodes):break
        except (AssertionError,ValueError):pass
        time.sleep(.7)
    buttons=[n for n in nodes if n['text']=='开始串流' and n['clickable']=='true']
    assert len(buttons)==1,'no start button'
    x,y,r,b=map(int,re.findall(r'\d+',buttons[0]['bounds']))
    tap((x+r)//2,(y+b)//2)
    pid=shell('pidof',app).strip()
    assert pid.isdigit()
    time.sleep(2)
    # A short, quiet loopback stimulus. Never change either device's volume.
    if os.environ.get('DESK_TEST_AUDIO')=='1':
        import winsound, wave, math, struct, io
        wav=io.BytesIO()
        with wave.open(wav,'wb') as f:
            f.setparams((1,2,48000,0,'NONE',''))
            f.writeframes(b''.join(struct.pack('<h',int(42*math.sin(i*2*math.pi*440/48000))) for i in range(36000)))
        winsound.PlaySound(wav.getvalue(),winsound.SND_MEMORY|winsound.SND_NODEFAULT)
    time.sleep(.8)
    print('active',report()[-3:],collect(pid)[-2:],flush=True)
    facts=sp.check_output(['powershell.exe','-NoProfile','-Command',r'''
    [Console]::OutputEncoding=[Text.Encoding]::UTF8
    $id0=PIDHERE
    $ErrorActionPreference='Stop'
    $g=Get-Process -Id $id0
    $proc=Get-CimInstance Win32_Process -Filter "ProcessId=$id0 OR ParentProcessId=$id0"
    $tcp=Get-NetTCPConnection -OwningProcess $id0 -ErrorAction SilentlyContinue
    $mods=$g.Modules|Where-Object {$_.ModuleName -match 'DeskMedia|nvEncodeAPI|d3d11|dxgi|Windows.Graphics.Capture|sunshine|foundation|nvwgf2umx|AudioSes'}
    [pscustomobject]@{tree=@($proc|Select-Object Name,ProcessId,ParentProcessId);tcp=@($tcp|Select-Object LocalPort,RemotePort,@{N='state';E={"$($_.State)"}});modules=@($mods|Select-Object -ExpandProperty ModuleName);existingHostProcesses=@(Get-Process -Name '*sunshine*' -ErrorAction SilentlyContinue|Select-Object ProcessName,Id)}|ConvertTo-Json -Depth 6 -Compress
    '''.replace('PIDHERE',str(p.pid))],timeout=14).decode('utf-8',errors='replace')
    facts=json.loads(facts.lstrip(chr(0xfeff)))
    if os.environ.get('DESK_TEST_FILES')=='1':
        # Existing ADB file engine, not evidence for the LAN share.
        temp=out/'transfer-test'
        temp.mkdir(exist_ok=True)
        run=sp.run([str(folder/'Check.exe'),'--device',str(transport),str(temp)],capture_output=True,timeout=60)
        facts['concurrentAdbFiles']={'exit':run.returncode,'checks':[x for x in run.stdout.decode('utf8','replace').splitlines() if x.startswith('PASS ')]}

    device=collect(pid)
    deadline=time.monotonic()+32
    while p.poll()==None and time.monotonic()<deadline and not any('end frames=' in line for line in report()):
        time.sleep(.65)
        if len(report())>50:break
        if any('worker error' in line for line in report()):break
        if len(device)>70:break
        device=collect(pid)
    device=collect(pid)
    result=dict(target=target,sha256={f.name:hashlib.sha256(f.read_bytes()).hexdigest() for f in (binary,folder/'DeskMedia.dll')},
                runtime=facts,windows=report(),android=device)
    (out/('device-'+format+'.json')).write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf8')
    print('runtime',facts,flush=True)
    print('finish',report()[-3:],device[-3:],flush=True)
    assert any('output=3440x1440' in x and re.search('rendered=[1-9]',x) for x in device),'no rendered frames'
finally:
    shell('am','force-stop','--user','0',app)
    after=read()
    save(adjust(after,old))
    print('test preference restoration verified',flush=True)
    if p and p.poll()==None:
        try:p.wait(timeout=6)
        except sp.TimeoutExpired:p.terminate();p.wait(timeout=10)

