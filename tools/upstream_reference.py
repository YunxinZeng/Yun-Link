"""Reconstitute verified upstream reference trees outside all AndroidDesk build roots.
Requires previously recorded GitHub trees. Each file verified as git blob, no executable run.
"""
from pathlib import Path
import sys, hashlib, json, concurrent.futures, requests, time, threading, collections
fs, vplus, dest = map(Path,sys.argv[1:4])
dest=Path("\\\\?\\" + str(dest.absolute()))
dest.mkdir(exist_ok=True,parents=True)
graphs={'foundation-sunshine':('AlkaidLab/foundation-sunshine','92e8a850158e50b8b78e43c8bb9668b1be7b7a36',fs/'fs.tree',fs/'source'),
        'moonlight-vplus':('qiin2333/moonlight-vplus','94bcac94ae43296cf80c3afc98af22ea224932d0',fs/'v.tree',vplus)}
local=threading.local()
urls={row[2]:row[3].removesuffix(".git").removeprefix("https://github.com/") for row in json.loads((Path(__file__).resolve().parents[1]/'docs/audit/modules.json').read_bytes())['links']}
def check(b,e):
    return hashlib.sha1(b'blob %d\0'%len(b)+b).hexdigest()==e['sha']
def put(entry):
    target,src,repo,ref,e=entry
    path=e['path']
    if not target.is_relative_to(dest) or '..' in target.parts:raise ValueError(target)
    target.parent.mkdir(exist_ok=True,parents=True)
    if not target.parent.resolve().is_relative_to(dest.resolve()) or target.is_symlink():raise ValueError(target)
    if target.is_file() and check(target.read_bytes(),e):return True
    data=src.read_bytes() if src.is_file() else None
    if data is None or not check(data,e):
        if not hasattr(local,'client'):local.client=requests.Session()
        for i in range(3):
            try:
                response=local.client.get('https://raw.githubusercontent.com/'+repo+'/'+ref+'/'+requests.utils.quote(path),timeout=(8,35))
                response.raise_for_status()
                if not check(response.content,e):raise ValueError('blob mismatch')
                data=response.content
                break
            except Exception as ex:
                if i==2:
                    print('missing',repo,path,str(ex)[:100],flush=True)
                    return False
                time.sleep(i+1)
    target.parent.mkdir(exist_ok=True,parents=True)
    target.write_bytes(data)
    return True
with concurrent.futures.ThreadPoolExecutor(12) as pool:
    for name,(repo,ref,meta,base) in reversed(graphs.items()):
        tree=json.loads(meta.read_bytes())['tree']
        jobs=[(dest/name/x['path'],base/x['path'],repo,ref,x) for x in tree if x['type']=='blob']
        n=sum(pool.map(put,jobs))
        print(name,ref,'superproject',n,len(jobs),flush=True)
        (dest/(name+'.manifest.json')).write_text(json.dumps(dict(commit=ref,verified=n,total=len(jobs),tree=tree),ensure_ascii=False),encoding='utf8')
        # Source submodules and headers for the Windows port, and the V+ source submodules.
        # Keep build dependency archives and unrelated platform binaries out of the app.
        def visit(tree,parent,original):
            for x in tree:
                if x['type']!='commit':continue
                key=x['sha']
                folder=parent/x['path']
                meta=fs/'deps'/(key+'.json')
                if not meta.is_file():
                    print('unavailable tree',folder,key,flush=True)
                    continue
                d=json.loads(meta.read_bytes())
                module=urls.get(key) or d.get('url','').split('/repos/')[-1].split('/git/')[0]
                localbase=original/x['path']
                if not localbase.is_dir():localbase=fs/'deps'/key[:12]
                if name=='foundation-sunshine' and not (x['path'].startswith('third-party/nvenc-headers/') or x['path'] in ('third-party/moonlight-common-c','third-party/nanors','third-party/ViGEmClient','third-party/moonlight-audio-haptics','enet','nanors','deps/obl')):continue
                items=[(folder/i['path'],localbase/i['path'],module,key,i) for i in d['tree'] if i['type']=='blob']
                n=sum(pool.map(put,items))
                print('module',folder.relative_to(dest),n,len(items),flush=True)
                visit(d['tree'],folder,localbase)
        visit(tree,dest/name,base)
