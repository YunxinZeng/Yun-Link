"""Walk all reachable submodule metadata independently of source-archive transfers."""
from fetch import *
def browse(args):
 name,s,url=args
 try:
  if 'github.com/' not in url:
   if (cache/s[:12]/'.gitmodules').exists():raise Exception('non-github nested')
   return [],'archive'
  gh=url.split('github.com/')[-1]
  tree=cache/(s+'.json')
  if not tree.exists():
   temp=cache/('meta-'+s[:12])
   def git(*args):return subprocess.check_output(['git','-C',str(temp),*args],stderr=subprocess.PIPE,timeout=75)
   temp.mkdir(exist_ok=True)
   git('init','--bare','-q')
   git('fetch','--depth=1','--filter=blob:none','--no-tags',url,s)
   data=git('ls-tree','-rz',s).decode().strip('\0').split('\0')
   meta=[dict(type=x.split()[1],path=x.split('\t')[1],sha=x.split()[2]) for x in data]
   tree.write_text(json.dumps(dict(tree=meta,sha=s,truncated=False)))
  obj=json.loads(tree.read_bytes()); assert not obj['truncated'] and obj['sha']==s
  rows=obj['tree']
  children=[]
  if any(i['type']=='commit' for i in rows):
   ini=cache/(s+'.ini')
   fetch(ini,['https://raw.githubusercontent.com/'+gh+'/'+s+'/.gitmodules'])
   children=mods(ini.read_text('utf8'),rows)
  print('tree',name,s[:8],len(rows),len(children),flush=True)
  return children,'tree'
 except Exception as e:print('fail',name,s,str(e)[:200],flush=True);return [],'error'
main(browse,'graph.json')

