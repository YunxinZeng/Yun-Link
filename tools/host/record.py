"""Archive only local host test artifacts. Never inspect other server installations."""
from pathlib import Path
import csv,collections,hashlib,json,shutil,sys,re
root=Path(__file__).resolve().parents[2]
native=root/'源码/Native'
dest=root/'docs/host-audit/port'
dest.mkdir(parents=True,exist_ok=True)
out=Path(sys.argv[1]).resolve()
objects=out/'host-obj'
def sha(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()
def git(p):
    b=p.read_bytes()
    return hashlib.sha1(b'blob %d\0'%len(b)+b).hexdigest()
def save(p,data):
    (dest/p).write_text(json.dumps(data,ensure_ascii=False,indent=2)+'\n',encoding='utf8')
files={str(x).lower():x for x in native.rglob('*') if x.is_file()}
units=collections.defaultdict(set)
inputs={}
for directory in ('Host','Foundation'):
    for f,info in json.loads((native/directory/'sources.json').read_bytes()).items():
        if directory=='Foundation':
            f=f.replace('build-deps/dist/Windows-AMD64/include/','av/').replace('nvenc-headers/','sdk/').replace('moonlight-common-c/','third-party/moonlight-common-c/')
        inputs[native/directory/f]=info
built={}
for dep in (objects/'deps').glob('*.json'):
    d=json.loads(dep.read_bytes())['Data']
    f=files[d['Source'].lower()]
    o=objects/(f.stem+'.obj')
    if not o.is_file():raise ValueError(o)
    built[o.name]=sha(o)
    for n in (d['Source'],*d['Includes']):
        if n.lower() in files:units[files[n.lower()]].add(o.name)
counts=collections.Counter()
with (dest/'host-compiled.csv').open('w',encoding='utf-8-sig',newline='') as stream:
    w=csv.writer(stream)
    w.writerow(('origin','source path','commit','upstream git blob','compiled SHA256','MSVC object(s)'))
    for f in sorted(units):
        record=inputs.get(f,{})
        blob=record.get('blob','')
        kind='original' if git(f)==blob else 'adapted' if blob else 'adapter'
        if record.get('local') and sha(f)!=record['local']:raise ValueError(f)
        w.writerow((kind,f.relative_to(root).as_posix(),record.get('commit',''),blob,sha(f),' | '.join(sorted(units[f]))))
        if f.suffix in ('.cpp','.c'):counts[kind]+=1
links=(objects/'AndroidDesk.Host.map').read_text(encoding='utf8',errors='replace').splitlines()
symbols=['DeskReadAnnounceV1','DeskTestHostV1','DeskTestPairStepV1','DeskTestPersistV1','DeskTestLookupV1','DeskTestNvencV1',
         'DeskTestDuplicationV1','parseRtspMessage','announce_video_request','getservercert_checked','clientchallenge@','serverchallengeresp@',
         'clientpairingsecret@','session_authorization@','register_session@launch_session_manager_t','claim_plaintext@launch_session_manager_t',
         'on_inbound@bridge_t','plan@video_fec','allocate@bitrate_budget_t','next_frame@duplication_t','create_encoder@nvenc_base@nvenc_1301','encode_frame@nvenc_base@nvenc_1301']
filtered=[]
for symbol in symbols:
    match=next((line for line in links if re.search(r'\s(?:\?)?'+re.escape(symbol),line)),None)
    if match:filtered.append(match.strip())
    else:print('no public map symbol',symbol)
(dest/'link-map.txt').write_text('\n'.join(filtered)+'\n',encoding='utf8')
for name in ('host-check.log','pair-check.log','decode.log'):
    shutil.copyfile(out/name,dest/(name+'.txt'))
outputs={f:sha(out/f) for f in ['AndroidDesk.Host.dll','AndroidDesk.HostCheck.exe','host-obj/AndroidDesk.Host.map',
    'vplus-obj/fixture.exe','vplus-obj/pair.jar','vplus-obj/Context.c','vplus-obj/NvHTTP.kt',
    'host-check.log','pair-check.log','decode.log']+['vplus-'+c+'.rtsp' for c in ['h264','hevc','av1']]+['synthetic.'+c for c in ['h264','hevc','av1']]}
for c in ['h264','hevc','av1']:
    packet=out/('vplus-'+c+'.rtsp')
    shutil.copyfile(packet,dest/(packet.name+'.txt'))
save('artifacts.json',dict(outputs=outputs,objects=built,sourceCountsIncludingTemplateIncludes=counts))
print('object count',len(built),'all dependencies in source tree',len(units),'C/C++',counts,outputs['AndroidDesk.Host.dll'])

