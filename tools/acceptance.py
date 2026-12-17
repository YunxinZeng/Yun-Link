"""Read-only verification unless --append is requested. Run without -O."""
from pathlib import Path
import sys,hashlib,json,re,argparse,zipfile,tempfile,collections
sys.path.insert(0,str(Path(__file__).resolve().parent/'parity'))
from verify import verify_lock
ROOT=Path(__file__).resolve().parents[1]
D=ROOT/'docs/requirements'
A=ROOT/'AndroidDesk-VPlus'
sys.path.insert(0,str(A))
from settings_port import contract,generate,REMOVED
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def load(p):return json.loads(p.read_bytes())
def write(p,obj):p.write_text(json.dumps(obj,ensure_ascii=False,indent=1)+'\n','utf8')
def freeze():
    source=D/'AndroidDesk-Requirements.md'
    assert digest(source)=='f8682bb9b4a8d2f9df1ae8103f5f392911503db33cb352811f9118771eda424c'
    upstream=verify_lock()
    groups={k:[] for k in ('OFFICE','VPLUS','EXISTING')}
    for x in upstream.values():
        groups['VPLUS'].append({**x,'precondition':'按来源提交与主机兼容矩阵逐项核对设备、权限及服务','test':x['expect']})
    for line in (D/'scope.txt').read_text('utf8').splitlines():
        if not line or line.startswith('#'):continue
        group,code,source,precondition,actions=line.split('|')
        for i,action in enumerate(actions.split('、'),1):
            groups[group].append(dict(id=f'{group}.{code}.{i:02}',title=action,source=source,precondition=precondition,
                expect=action+'，满足统一需求中的边界、异常与恢复要求',test='在指定设备执行「'+action+'」，记录输入、输出、失败恢复和复现证据'))
    p=D/'baseline.json'
    if p.exists():
        old=load(p)
        for group,rows in groups.items():
            indexed={v['id']:v for v in rows}
            for v in old['groups'][group]:
                assert indexed.pop(v['id'])==v,'baseline drift: '+v['id']
            groups[group]=old['groups'][group]+list(indexed.values())
    data=dict(requirements_sha256=digest(D/'AndroidDesk-Requirements.md'),base='91c89c31096d151699362e7356bfb1c455172ad9',
              vplus='94bcac94ae43296cf80c3afc98af22ea224932d0',foundation_snapshot='92e8a850158e50b8b78e43c8bb9668b1be7b7a36',
              foundation_release='d1bf61510a20169f012deb1d8035ab9fe952696e',audio='b3f97c3bb7500ea7b1985aea568e5c7b40308d3b',
              submodules=load(ROOT/'docs/audit/modules.json')['links'],groups=groups)
    return data
def append():
    b=freeze()
    p=D/'baseline.json'
    write(p,b)
    f=D/'evidence.json'
    e=load(f) if f.exists() else {'builds':{},'items':{}}
    for group,rows in b['groups'].items():
        for x in rows:
            e['items'].setdefault(x['id'],dict(group=group,local=None,reuse=None,ui=None,chain=None,build=None,compiled=False,
                implemented=False,ported=False,connected=False,runtime='untested',device='untested',observations=[],remaining='逐项定位和验证，缺少运行证据'))
    write(f,e)
    with (D/'history.jsonl').open('a',encoding='utf8') as h:
        print(json.dumps(dict(sha256=digest(p),counts={k:len(v) for k,v in b['groups'].items()})),file=h)
def boundary(tree,apk):
    main=tree/'app/src/main'
    java=main/'java/com/limelight'
    fixture=tree/'app/src/test/fixtures/preferences.xml'
    assert digest(fixture)==load(A/'sources.lock.json')['app/src/main/res/xml/preferences.xml'] or hashlib.sha256(fixture.read_bytes().replace(b'\r\n',b'\n')).hexdigest()==load(A/'sources.lock.json')['app/src/main/res/xml/preferences.xml']
    assert not (main/'res/xml/preferences.xml').exists()
    with tempfile.TemporaryDirectory() as tmp:
        generate(Path(tmp),fixture)
        assert digest(Path(tmp)/'DeskContract.kt')==digest(java/'DeskContract.kt'),'parameter contract changed'
    specs=list(contract(fixture))
    sections=(A/'DeskSections.kt').read_text('utf8')
    keys=[key for row in re.findall(r' to "([^"]+)"\.split\(" "\)',sections) for key in row.split()]
    assert collections.Counter(keys)==collections.Counter(x['key'] for x in specs),'missing or duplicate control'
    commands=(A/'DeskCommands.kt').read_text('utf8')
    for x in specs:
        if x['type']=='command':assert x.get('url') or '"'+x['key']+'"' in commands,x['key']
    for p in A.glob('Desk*.kt'):assert digest(java/p.name)==digest(p),'rebuild '+p.name
    raw=(main/'AndroidManifest.xml').read_text('utf8')
    assert all(t in raw for t in ['.DeskSettings','.DeskHome','.DeskHosts','@drawable/desk_logo'])
    banned=r'\b(?:StreamSettings|SettingsFragment|SettingsPreferenceAdapter|SettingsDetailPreferenceAdapter|SettingsDetailPresentation|SettingsCardStyle|applyHighlightedSummary|setPreferencesFromResource|PreferenceFragmentCompat)\b|R\.xml\.preferences\b|(?:PcView|AppView)::class\.java'
    assert not re.search(banned,raw)
    for p in (main/'java').rglob('*'):
        if p.suffix not in ['.java','.kt']:continue
        s=p.read_text('utf8')
        assert not re.search(banned,s),p
        if p.name.startswith('Desk'):
            assert not re.search(r'setOnClickListener\s*\{\s*\}|\.action\([^\n]*\)\s*\{\s*\}|TODO\(',s),p
    for name,checks in {
        'DeskHome.kt':['DeskSettings::class.java','DeskHosts::class.java'],
        'DeskSettings.kt':['store.setDisplay','store.custom','store.rate','store.set(p','store.dependency','matches(it,q)'],
        'DeskParameters.kt':['P.readPreferences','validateResolutionInput','CustomResolutionsStore.add','LegacySettingsModeStore','DisplayChoiceLists.recommendedBitrate'],
        'DeskHosts.kt':['ServerHelper.createStartIntent','getPairState()'],
        'Game.kt':['deskControls.open','setResolution(prefConfig.width','setBitrate(prefConfig.bitrate)','setFecPercentage','setResolutionScale','resolutionSwitchController.start'],
        'DeskOverlay.kt':['controller.applyDisplayDraft','controller.applySelectedBitrate'],
        'nvstream/NvConnection.kt':['MoonBridge.startConnection','context.negotiatedHeight'],
        'binding/video/MediaCodecDecoderRenderer.kt':['DeskVideo.decoded']
    }.items():
        s=(java/name).read_text('utf8')
        for term in checks:assert term in s,(name,term)
    if apk:
        with zipfile.ZipFile(apk) as z:
            assert 'res/xml/preferences.xml' not in z.namelist()
            for f in z.namelist():
                if re.fullmatch(r'classes\d*\.dex',f):
                    payload=z.read(f)
                    for name in REMOVED:assert b'Lcom/limelight/preferences/'+name.encode()+b';' not in payload,(f,name)
            for abi in ('arm64-v8a','armeabi-v7a'):
                assert any(f.startswith('lib/'+abi+'/') and 'moonlight' in f for f in z.namelist()),abi
    print('STATIC ONLY:',len(specs),'setting contracts and selected UI references checked. Visual quality and runtime routes unverified.')
def route_blockers(root, tree=None, apk=None):
    """Known regressions only. Absence of signatures cannot establish runtime routing."""
    checks = [
        ('源码/DeskAccess.cs', r'\bnew\s+StreamHost\s*\(', 'WPF still constructs the legacy streaming host'),
        ('源码/Build.ps1', r'\}\s*elseif\s*\(\s*!\$Check\s*\)\s*\{\s*&\s*"[^"]*BuildMedia\.ps1"',
         'normal WPF build still selects legacy media'),
        ('AndroidDesk-VPlus/MainActivity.java', r'headers\.put\(\s*"X-Desk-Display"', 'Android still sends the legacy display header'),
        ('AndroidDesk-VPlus/DeskHome.kt', r'\bDirectOptions\.show\s*\(', 'legacy quality editor remains reachable'),
    ]
    for name, pattern, reason in checks:
        path = root / name
        if path.is_file():
            text = path.read_text('utf8')
            match = re.search(pattern,text)
            if match:
                line = text.count('\n',0,match.start()) + 1
                yield f'{name}:{line} {reason}'
    if tree is None or apk is None:
        yield 'full acceptance requires the generated Android tree and its APK (--tree and --apk)'
    if apk is not None:
        with zipfile.ZipFile(apk) as archive:
            for name in archive.namelist():
                if re.fullmatch(r'classes\d*\.dex',name) and b'X-Desk-Display' in archive.read(name):
                    yield f'{name} contains X-Desk-Display, review the legacy stream path'
                if name.lower().endswith(('.apk','.apks','.xapk')):
                    yield f'{name} nested application package requires review'

def mount_blockers(root):
    """Check the current WPF wiring. Update these checks if an equivalent route moves."""
    checks = {
        'EXISTING.MOUNT.01': {
            'Files.xaml': ['x:Name="Mount"'],
            'FileManagerWindow.cs': ['Button("Mount",Mount)', 'MountPath(null)', 'path=path??Right.Current',
                                     'new NativeDrive(remote,path)', 'd.Start()', 'if(drive.Busy)', 'd.Dispose()'],
            'NativeDrive.cs': ['CfConnectSyncRoot(Cache,', 'DefineDosDevice(0,name,Cache)', 'void Fetch('],
            'DriveChanges.cs': ['Conflict.DriveWrite', 'Transfers.Run(job,ct)'],
            'Build.ps1': ['NativeDrive.cs', 'DriveChanges.cs', 'FileManagerWindow.cs', 'Files.xaml'],
        },
        'EXISTING.FILE.14': {
            'Panel.xaml': ['x:Name="MapWifi"'],
            'DeskAccess.cs': ['On("MapWifi",()=>OpenWifi(true))', 'view.MountPath(AdbFileEndpoint.Storage)'],
        },
        'EXISTING.FILE.15': {
            'FileManagerWindow.cs': ['queue.Disconnect();Detach();', 'retained=d.Cache'],
            'NativeDrive.cs': ['DefineDosDevice(6,Letter,Cache)', 'CfDisconnectSyncRoot(key)'],
        },
    }
    for key, sources in checks.items():
        for name, tokens in sources.items():
            path = root / '源码' / name
            source = path.read_text('utf8') if path.is_file() else ''
            source = re.sub(r'<!--.*?-->|/\*.*?\*/|(?m:^\s*(?://|#)[^\n]*)', '', source, flags=re.S)
            compact = ''.join(source.split())
            missing = [t for t in tokens if ''.join(t.split()) not in compact]
            if missing:
                yield f'{key} review virtual drive path in {name}, missing {missing}'

def audit_only_hashes():
    # Archived WSS sessions and offline HostCheck logs stay ineligible even if copied.
    audit=ROOT/'docs/host-audit'
    return {digest(p) for p in audit.rglob('*') if p.is_file()}

def check_pass_evidence(key, item, builds, phase, audit_only):
    """A module run may support partial work, never a product or physical-device pass."""
    build_id=item['build']
    build=builds[build_id]
    outputs=build.get('outputs',{})
    if (build.get('kind')!='product' or 'hostcheck' in build_id.casefold()
            or any(Path(n).name.casefold()=='androiddesk.hostcheck.exe' for n in outputs)
            or not outputs or not all(re.fullmatch(r'[0-9a-fA-F]{64}',h) for h in outputs.values())):
        raise ValueError(f'{key} {phase} requires a product build with artifact hashes, not an offline fixture')
    for observation in item['observations']:
        if observation.get('phase')!=phase or observation.get('build')!=build_id:
            continue
        if observation.get('entry')!='product' or (phase=='device' and observation.get('physical') is not True):
            continue
        for name,sha in observation['files'].items():
            path=(D/name).resolve()
            if (sha not in audit_only and path.is_file() and path.stat().st_size
                    and digest(path)==sha):
                return
    raise ValueError(f'{key} {phase} missing matching product-entry evidence for {build_id}')

def run(strict,tree=None,apk=None):
    b=freeze()
    assert b==load(D/'baseline.json')
    h=[json.loads(x) for x in (D/'history.jsonl').read_text('utf8').splitlines()]
    assert digest(D/'baseline.json')==h[-1]['sha256']
    e=load(D/'evidence.json')
    ids=[x['id'] for group in b['groups'].values() for x in group]
    assert len(ids)==len(set(ids)) and set(ids)==set(e['items'])
    pending=[]
    audit_only=audit_only_hashes()
    for group,rows in b['groups'].items():
        n=len(rows);stats=collections.Counter()
        for row in rows:
            k=row['id'];item=e['items'][k]
            assert item['group']==group
            for flag in ('implemented','ported','connected','compiled'):
                if item[flag]:stats[flag]+=1
            if item['connected']:assert item['ui'] and item['chain'],k
            if item['ported']:assert item['reuse'] and item['local'],k
            if item['compiled']:assert item['build'] in e['builds'],k
            for phase in ('runtime','device'):
                state=item[phase];assert state in ('pass','partial','failed','blocked','untested')
                stats[phase+'.'+state]+=1
                if state=='pass':
                    assert item['compiled'] and item['observations'] and item['local'] and item['chain'],k
                    check_pass_evidence(k,item,e['builds'],phase,audit_only)
            for obs in item['observations']:
                assert obs['result'] and obs['environment'] and obs['files'],k
                for name,sha in obs['files'].items():
                    assert digest(D/name)==sha,k
            if not (item['implemented'] and item['connected'] and item['runtime']=='pass' and item['device']=='pass' and
                    (group!='VPLUS' or item['ported'])):pending.append(k)
        metrics=['implemented','ported','connected','runtime.pass','device.pass']
        print(group,n,', '.join(f'{k}={stats[k]}/{n} ({stats[k]/n:.2%})' for k in metrics))
        print('  ',{k:v for k,v in stats.items() if k.startswith(('runtime.','device.'))})
    print('pending',len(pending),'of',len(ids))
    if strict:
        blockers=list(route_blockers(ROOT,tree,apk)) + list(mount_blockers(ROOT))
        active_builds={v['build'] for v in e['items'].values() if v['device']=='pass'}
        if apk is not None and digest(apk) not in {
            value.lower() for build_id,build in e['builds'].items() if build_id in active_builds and build.get('kind')=='product'
            for name,value in build.get('outputs',{}).items() if name.lower().endswith('.apk')
        }:
            blockers.append('APK SHA-256 is absent from physical-device pass records')
        for reason in blockers:
            print('BLOCK',reason)
        if pending or blockers:
            raise SystemExit(f'NOT ACCEPTED: {len(pending)} pending items, {len(blockers)} delivery blockers')
if __name__=='__main__':
    if not __debug__:raise SystemExit('Do not run with -O')
    p=argparse.ArgumentParser()
    p.add_argument('--append',action='store_true')
    p.add_argument('--strict',action='store_true')
    p.add_argument('--tree',type=Path)
    p.add_argument('--apk',type=Path)
    args=p.parse_args()
    if args.append:append()
    if args.tree:boundary(args.tree,args.apk)
    run(args.strict,args.tree,args.apk)
