"""Fetch pinned dependency trees, walking gitlinks, without running upstream scripts."""
import concurrent.futures as cf,requests,re,configparser,sys,time,hashlib,json,tarfile,threading,subprocess
from pathlib import Path
cache=Path(sys.argv[1]).absolute()
cache.mkdir(exist_ok=True)
def fetch(file,urls):
 if file.exists():return
 for attempt in range(3):
  try:
   url=urls[attempt%len(urls)]
   with requests.get(url,timeout=(12,70),stream=True) as r:
    r.raise_for_status()
    tmp=file.with_suffix(file.suffix+'.part')
    with tmp.open('wb') as out:
     for c in r.iter_content(256*1024):out.write(c)
    tmp.replace(file)
    return
  except Exception as ex:err=str(ex);time.sleep(1)
 raise Exception(err)
def mods(txt,items):
 c=configparser.ConfigParser(interpolation=None,strict=False);c.read_string(txt)
 urls={c[k]['path']:c[k]['url'].removesuffix('.git') for k in c.sections()}
 return [(i['path'],i['sha'],urls.get(i['path'],'')) for i in items if i['type']=='commit']
def get(args):
 name,sha,url=args
 dest=cache/sha[:12]
 try:
  gh=url.split('github.com/')[-1]
  tree=cache/(sha+'.json')
  if 'github.com/' in url:
   try:
    fetch(tree,['https://api.github.com/repos/'+gh+'/git/trees/'+sha+'?recursive=1'])
    obj=json.loads(tree.read_bytes())
    assert not obj['truncated'] and obj['sha']==sha
    items=obj['tree']
   except Exception:
    if not tree.is_file():items=[]
    else:raise
   urls=['https://codeload.github.com/'+gh+'/tar.gz/'+sha,'https://codeload.github.com/'+gh+'/legacy.tar.gz/'+sha]
  else:
   items=[];urls=[url+'/-/archive/'+sha+'/'+url.split('/')[-1]+'-'+sha+'.tar.gz']
  children=[]
  if any(i['type']=='commit' for i in items):
   ini=cache/(sha+'.ini')
   fetch(ini,['https://raw.githubusercontent.com/'+gh+'/'+sha+'/.gitmodules'])
   children=mods(ini.read_text('utf8'),items)
  size=sum(i.get('size',0) for i in items)
  if size>210000000:
   print('large',name,sha,size,flush=True)
   return children,'tree-only'
  tar=cache/(sha+'.tgz')
  fetch(tar,urls)
  if not (dest/'.scan-complete').exists():
   with tarfile.open(tar,'r:gz') as data:
    for m in data:
     if not m.isfile():continue
     p=dest/m.name.partition('/')[2]
     if not p.resolve().is_relative_to(dest.resolve()):raise ValueError(m.name)
     p.parent.mkdir(parents=True,exist_ok=True)
     p.write_bytes(data.extractfile(m).read())
   (dest/'.scan-complete').write_text(sha)
  if not items and (dest/'.gitmodules').exists():raise Exception('missing gitlink metadata')
  print('ok',name,sha[:8],len(items),flush=True)
  return children,'snapshot' if items else 'archive'
 except Exception as e:
  print('fail',name,sha,str(e)[:200],flush=True)
  return locals().get('children',[]),'error'
def main(worker=get, filename='modules.json'):
 v=Path(sys.argv[2]);fs=Path(sys.argv[3]);links=[]
 for name,rows,ini in [('FS',json.loads(fs.read_bytes())['tree'],fs.with_suffix('.modules')),('V',[dict(path=x.split('\t')[1],sha=x.split()[2],type='commit') for x in subprocess.check_output(['git','-C',str(v.parent/'vptree'),'ls-tree','-r','HEAD']).decode().splitlines() if x.startswith('160000')],v/'.gitmodules')]:
  for path,sha,url in mods(ini.read_text('utf8'),rows):links.append((name,path,sha,url))
 visited={};queue=links[:]
 with cf.ThreadPoolExecutor(8) as pool:
  while queue:
   work={}
   for parent,name,sha,url in queue:
    if sha not in visited and sha not in work:work[sha]=pool.submit(worker,(name,sha,url))
   queue=[]
   for sha,job in work.items():
    kids,visited[sha]=job.result()
    for path,s,u in kids:
     entry=(sha,path,s,u)
     queue.append(entry);links.append(entry)
    (cache/filename).write_text(json.dumps({'links':links,'states':visited},indent=2))
if __name__=='__main__':main()

