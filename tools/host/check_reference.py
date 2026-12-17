from pathlib import Path
import json,sys,hashlib,csv
fs=Path(sys.argv[1])
dest=Path("\\\\?\\"+str(Path(sys.argv[2]).resolve()))
root=Path(__file__).resolve().parents[2]
def verify_blob(path,blob):
    if not path.is_file():return False
    data=path.read_bytes()
    return hashlib.sha1(b'blob %d\0'%len(data)+data).hexdigest()==blob
def check(tree,folder,commit):
    entries=[e for e in tree if e['type']=='blob']
    verified=sum(verify_blob(folder/e['path'],e['sha']) for e in entries)
    row=[str(folder.relative_to(dest)).replace('\\','/'),commit,verified,len(entries)]
    print(*row) if folder.parent==dest else None
    yield row
    for e in tree:
        if e['type']!='commit': continue
        module=folder/e['path']
        meta=fs/'deps'/(e['sha']+'.json')
        if not module.is_dir() or not meta.is_file():
            yield [str(module.relative_to(dest)).replace('\\','/'),e['sha'],0,'no tree' if not meta.is_file() else 'omitted']
            continue
        sub=json.loads(meta.read_bytes())
        if sub.get('truncated') or sub['sha']!=e['sha']:raise ValueError(module)
        yield from check(sub['tree'],module,e['sha'])
with (root/'docs/host-audit/reference.csv').open('w',encoding='utf-8-sig',newline='') as f:
    w=csv.writer(f)
    w.writerow(['path','gitlink or recorded commit','verified blobs','total blobs'])
    for name in ('foundation-sunshine','moonlight-vplus'):
        d=json.loads((dest/(name+'.manifest.json')).read_bytes())
        w.writerows(check(d['tree'],dest/name,d['commit']))

