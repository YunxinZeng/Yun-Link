"""Static inventory. Candidates stay separate from audited feature contracts."""
import argparse,hashlib,json,re,xml.etree.ElementTree as ET,collections,os,subprocess,sys,bisect
from pathlib import Path
root=Path(__file__).resolve().parents[2]
doc=root/'docs';audit=doc/'audit'
def js(obj):return json.dumps(obj,ensure_ascii=False,separators=(',',':'),sort_keys=True)
def sha(b):return hashlib.sha256(b).hexdigest()
def write(p,data):p.write_text(data,encoding='utf8',newline='\n')
def lines(p,rows):write(p,''.join(js(x)+'\n' for x in rows))
def read(p):return p.read_text('utf8',errors='replace')
def load(p):return json.loads(p.read_bytes())
def rows(p):return [json.loads(i) for i in read(p).splitlines() if i]
vp='94bcac94ae43296cf80c3afc98af22ea224932d0'
fs='92e8a850158e50b8b78e43c8bb9668b1be7b7a36'
audio='b3f97c3bb7500ea7b1985aea568e5c7b40308d3b'
skip={'.git','.cxx','.gradle','.kotlin','build','__pycache__','node_modules'}
def walk(directory):
 for path,dirs,files in os.walk(directory):
  dirs[:]=sorted(set(dirs)-skip)
  for f in sorted(files):
   if f not in ['local.properties','google-services.json','.scan-complete'] and not f.endswith(('.jks','.keystore','.pyc')):
    yield Path(path)/f
def attrs(e):return {k.split('}')[-1]:v for k,v in e.attrib.items()}
def resources(client):
 vals={}
 for locale in ('values','values-zh','values-zh-rCN'):
  for file in sorted((client/'app/src/main/res'/locale).glob('*.xml')):
   for e in ET.parse(file).getroot():
    name=e.attrib.get('name')
    if e.tag=='string':vals['@string/'+name]=''.join(e.itertext()).strip()
    if e.tag in ('array','string-array','integer-array'):vals['@array/'+name]=[''.join(v.itertext()).strip() for v in e]
 return vals
def prefs(client):
 out={};vals=resources(client)
 file='app/src/main/res/xml/preferences.xml';s=read(client/file)
 def scan(e,group):
  a=attrs(e);key=a.get('key','');kind=e.tag.split('.')[-1]
  if key and kind!='PreferenceCategory':
   name=a.get('title',key);title=vals.get(name,name)
   fields={k:vals.get(x,x) for k,x in a.items() if k in ('entries','entryValues','defaultValue','dependency','min','max','step','keyStep','persistent','divisor','enabled','isPreferenceVisible')}
   out[key]=dict(kind=kind,group=group,title=title,fields=fields,at=file+':'+str(s.count('\n',0,s.index('key="'+key+'"'))+1))
  for child in e:scan(child,group+[key] if key else group)
 scan(ET.fromstring(s),[])
 return out
rules={
 'gradle':r'^\s*(?:include\s+|project\(|implementation[ (]|api[ (]|externalNativeBuild|abiFilters|ndkVersion|productFlavors|apply plugin|id [\'"])',
 'native':r'^\s*(?:LOCAL_MODULE\s*[:=]|add_(?:library|executable|subdirectory)\s*\(|FetchContent_Declare\(|#pragma comment\(lib)',
 'manifest':r'<(?:activity(?:-alias)?|receiver|provider|service|uses-permission|uses-feature|action)\b',
 'pref':r'android:key=|(?:\b(?:const val|static final String)\s+\w*(?:PREF|KEY|_SETTING)\w*\s*=\s*"|(?:\.get|\.put)(?:String|StringSet|Boolean|Int|Float|Long)\(\s*"|(?:findPreference|removePreference)(?:<[^>]+>)?\()',
 'compose':r'@Composable\b|(?:onClick|onCheckedChange|onLongClick|onValueChange)\s*=|\.clickable[ ({]|\.combinedClickable[ ({]',
 'menu':r'\b(?:MenuOption|StreamAction|gameMenuChildDialogOption)\(|(?:shortcut|QuickAction|float_ball|game_menu_|MenuItem|menu\.add\()',
 'input':r'\b(?:KEYCODE_|ACTION_|SOURCE_|AXIS_|BUTTON_|WM_(?:INPUT|POINTER|TOUCH|KEY)|on(?:Key|Touch|GenericMotion|Input|CapturedPointer)|dispatch(?:Key|Touch|GenericMotion)|send(?:Pen|Mouse|Touch|Keyboard|Controller))\w+',
 'jni':r'\b(?:JNIEXPORT|Java_\w+|JNINativeMethod|RegisterNatives|System\.loadLibrary|external fun|native\s+(?:int|boolean|float|long|void|byte|String|short|double)\b)',
 'condition':r'\b(?:Build\.(?:VERSION|MANUFACTURER|MODEL|SOC_|DEVICE|HARDWARE|BRAND|SUPPORTED)|hasSystemFeature|isSupported|isAvailable|supports[A-Z]|isVisible\s*=|isEnabled\s*=|visibility\s*=|removePreference|#if(?:def)?\s|defined\()',
 'experimental':r'(?i)\b(?:experiment\w*|developer\w*|prototype|legacy\w*|featureflag\w*|debugonly|BuildConfig.DEBUG)|实验|隐藏|开发者',
 'host':r'(?:\b\w+_f\(\s*vars,|\.resource\[|(?:^|\s)(?:v-model|@click|defineProps|invoke\(|#\[tauri::command\])|(?:\.route|register_route)\()',
 'suspect':r'\b(?:TODO|FIXME|NotImplementedError|UnsupportedOperationException|placeholder|stub)\b|(?:->|=>|\))\s*\{\s*\}',
 'test':r'@Test\b|^\s*(?:TEST(?:_F|_P)?\(|(?:it|test|describe)\(|def test_)',
 'document':r'^(?:#{1,6}\s|[-*+]\s|\|\s*[^- ]|\d+[.)]\s|<summary>)'}
rx={k:re.compile(v) for k,v in rules.items()}
def inventory(paths,out):
 counts=collections.Counter();files=[];ids=collections.defaultdict(list)
 import gzip
 with (out/'signals.jsonl.gz').open('wb') as z,gzip.GzipFile(fileobj=z,mode='wb',mtime=0,compresslevel=4) as stream:
  for prefix,d in paths.items():
   for p in walk(d):
    f=prefix+'/'+p.relative_to(d).as_posix()
    b=p.read_bytes();files.append((f,len(b),sha(b)));ids[p.name].append(f)
    if b'\0' in b[:8000]:continue
    suf=p.suffix.lower()
    if suf in ('.svg','.lock','.map','.pem','.po') or '.min.' in f:continue
    docfile=suf in ['.rst','.md','.txt','.adoc'] and p.name!='CMakeLists.txt'
    active=['document','experimental','suspect'] if docfile else ['native','jni','host','input','condition','experimental','test','suspect'] if suf in ['.h','.hpp','.cpp','.c','.cc','.mm','.m','.rs'] else ['pref','manifest','input','menu','experimental','suspect'] if suf=='.xml' else list(rx)[:-1]
    if '/res/values-' in f and 'zh-rCN' not in f:active=['pref','manifest']
    active=[(k,rx[k].search) for k in active]
    for n,line in enumerate(b.decode('utf8','replace').splitlines(),1):
     if not line.strip():continue
     kinds=[k for k,match in active if match(line[:4096])]
     if not kinds and ('/changelogs/' in f or 'CHANGELOG' in f):kinds=['document']
     if kinds:
      counts.update(kinds);stream.write((js([f,n,kinds,line.strip()[:220]])+'\n').encode())
 lines(out/'files.jsonl',files)
 return counts,ids
def index(client,host,panel):
 features={};vals=resources(client);pref=prefs(client)
 def add(id,title,at,check,**props):
  item=dict(id=id,title=title,source=at,expect=check,**props)
  if id in features:assert features[id]['title']==title,id
  else:features[id]=item
 for k,p in pref.items():
  kind=p['kind']
  if kind=='PreferenceScreen':condition='进入子页、返回保留位置，验证条件切换和遥控器焦点'
  elif kind in ('Preference','SponsorPreference','WebLauncherPreference'):condition='执行并观测目标动作、取消、失败恢复与设备限制'
  else:condition='逐值及边界修改，重启读回，核对生效端与条件、回退和恢复'
  add('V.pref.'+k,str(p['title']),'V/'+p['at'],condition,contract=p)
  if isinstance(p['fields'].get('entryValues'),list):
   for idx,value in enumerate(p['fields']['entryValues']):
    labels=p['fields'].get('entries',[])
    label=labels[idx] if isinstance(labels,list) and idx<len(labels) else value
    add('V.choice.'+k+'.'+value,str(p['title'])+' / '+str(vals.get(label,label)),'V/'+p['at'],'选中后读回 '+value+'，在实际会话中核对该模式与回退',parent='V.pref.'+k)
 j='app/src/main/java/com/limelight/'
 def matches(d,f,pattern):
  s=read(d/f);breaks=[m.start() for m in re.finditer('\n',s)]
  for m in re.finditer(pattern,s,re.M):yield m,f+':'+str(1+bisect.bisect_left(breaks,m.start()))
 for m,at in matches(client,j+'StreamAction.kt',r'"([^"]+)" to StreamAction\('):
  k=m[1];add('V.quick.'+k,'快捷操作 / '+k,'V/'+at,'从快捷栏和支持的手势执行，核对焦点、权限与主机响应')
 for m,at in matches(client,j+'gamemenu/GameMenu.kt',r'(?:MenuOption|gameMenuChildDialogOption)\(\s*(?:label\s*=\s*)?(?:game\.)?getString\(R\.string\.(\w+)'):
  k=m[1];add('V.menu.'+k,'串流菜单 / '+vals.get('@string/'+k,k),'V/'+at,'会话中打开、操作，核对状态回读与输入归还')
 for m,at in matches(client,j+'binding/video/PerformanceInfo.kt',r'^\s*var (\w+):'):
  k=m[1]
  if k!='context':add('V.metric.'+k,'性能观测 / '+k,'V/'+at,'核对采样源、单位、窗口重置和无数据表现')
 for m,at in matches(client,j+'preferences/PreferenceConfiguration.kt',r'const val (?!LEGACY)\w+(?:_STRING|_KEY)\s*=\s*"((?:checkbox_|pref_|seekbar_|list_)[a-zA-Z_0-9]+)"'):
  k=m[1]
  if k not in pref:add('V.extra.'+k,'非 XML 偏好 / '+k,'V/'+at,'定位动态入口或迁移分支，验证读写与实际行为，兼容旧值')
 for m,at in matches(host,'src/config.cpp',r'(\w+_f)\(\s*vars,\s*"([^"]+)"([^;]*?);'):
  k=m[2];add('FS.config.'+k,'主机参数 / '+k,'FS/'+at,'保存、重载并测量主机生效值及无效值处理',parser=m[1],binding=' '.join(m[3].split()))
 for p in sorted((host/'src').rglob('*.cpp')):
  f=p.relative_to(host).as_posix()
  for m,at in matches(host,f,r'(\w+)\.resource\["([^"]+)"\]\["([A-Z]+)"\]'):
   verb=m[3];url=m[2];scope='client' if 'nvhttp' in f else 'admin'
   if '/api/' not in url and scope=='admin':continue
   key=scope+'.'+m[1]+'.'+verb+'.'+url
   add('FS.route.'+sha(key.encode())[:14],scope+' / '+m[1]+' '+verb+' '+url,'FS/'+at,'通过授权会话核对结果、权限拒绝、重连与失败提示')
 if panel:
  for p in sorted((panel/'src-tauri/src').rglob('*.rs')):
   f=p.relative_to(panel).as_posix()
   for m,at in matches(panel,f,r'#\[tauri::command[^\]]*\]\s*(?:pub(?:\(crate\))?\s+)?(?:async\s+)?fn\s+(\w+)'):
    k=m[1];add('FS.panel.'+k,'控制面板操作 / '+k,'Panel/'+at,'核对原生操作、异常与 UI 状态同步')
 return features,add


def scan(args):
 w=args.cache;v=args.vplus;h=args.host
 deps=w/'deps';graph=load(deps/'graph.json')
 assert not [s for s in graph['states'].values() if s=='error']
 panel=next(deps.glob('febcdaba93b4'))
 paths={'V':v,'FS':h,'Panel':panel,'Haptics':args.audio}
 assert load(w/'fs.tree')['sha']==fs
 assert subprocess.check_output(['git','-C',str(v.parent/'vptree'),'rev-parse','HEAD']).decode().strip()==vp
 expected={}
 for key,path in [('V','v.tree'),('FS','fs.tree')]:
  bad=[]
  for e in load(w/path)['tree']:
   if e['type']!='blob':continue
   p=paths[key]/e['path']
   if p.is_file():
    b=p.read_bytes()
    def correct(data):return hashlib.sha1(b'blob '+str(len(data)).encode()+b'\0'+data).hexdigest()==e['sha']
    if correct(b) or correct(b.replace(b'\r\n',b'\n')):continue
   bad.append(e['path'])
  if any(Path(i).suffix.lower() not in ['.webp','.mp4','.gif','.svg','.png','.jpg','.ico','.icns'] for i in bad):raise ValueError(bad[:12])
  expected[key]=bad
 write(audit/'media-exceptions.json',js(expected))
 modules=[];trees=[]
 for s,state in graph['states'].items():
  d=deps/s[:12]
  meta=deps/(s+'.json')
  entries=load(meta)['tree'] if meta.exists() else []
  if s.startswith('57ee0cfb'):d=w/'amf'
  if s.startswith('1b6a3546'):d=w/'bd'
  if d.is_dir() and d!=panel and s[:12] not in ('1b6a3546',):paths['dep-'+s[:12]]=d
  count=0
  for e in entries:
   if e['type']=='tree':continue
   local=d/e['path']
   if local.is_file():count+=1
   trees.append([s,e['path'],e['sha'],e['type']])
  modules.append(dict(commit=s,metadata=state,objects=sum(e['type']=='blob' for e in entries),materialized=count))
 if (w/'bd').is_dir():paths['build-deps']=w/'bd'
 import gzip
 with gzip.open(audit/'dependency-trees.jsonl.gz','wt',encoding='utf8') as z:
  for x in trees:z.write(js(x)+'\n')
 write(audit/'modules.json',js(dict(links=graph['links'],modules=modules)))
 counts,ids=inventory(paths,audit)
 write(audit/'signals.json',js(counts))
 features,add=index(v,h,panel)
 for line in read(Path(__file__).with_name('cases.txt')).splitlines():
  if not line or line.startswith('#'):continue
  scope,group,file,titles=line.split('|')
  owners=[x for x in ids[file] if x.startswith(scope+'/')]
  if file=='audio.cpp':owners=['FS/src/audio.cpp']
  assert len(owners)==1,(group,owners)
  for k in titles.split(','):
   add(scope+'.case.'+group+'.'+sha(k.encode())[:10],group+' / '+k,owners[0],'同输入、同主机及同设备与原版对照；核对 '+k+' 的结果、异常与恢复',review='behavior')
 lock=doc/'feature-baseline.jsonl'
 old=rows(lock) if lock.exists() else []
 oldids={f['id'] for f in old}
 for item in old:
  if item['id'] in features and features[item['id']]!=item:raise ValueError('contract changed: '+item['id'])
 new=[features[k] for k in sorted(features.keys()-oldids)]
 if new:
  if old and not args.append:raise SystemExit('new cases found, rerun --append: '+str(len(new)))
  with lock.open('a',encoding='utf8',newline='\n') as z:
   for x in new:z.write(js(x)+'\n')
  with (doc/'baseline-history.jsonl').open('a',encoding='utf8',newline='\n') as z:
   z.write(js(dict(n=len(old)+len(new),sha256=sha(lock.read_bytes()),vplus=vp,foundation=fs,haptics=audio))+'\n')
 print('signals',counts,'previous',len(old),'added',len(new),'index',len(features),'unresolved',list(oldids-features.keys())[:10])
 if oldids-features.keys():raise SystemExit('removed upstream records require review')
if __name__=='__main__':
 p=argparse.ArgumentParser()
 for arg in ('cache','vplus','host','audio'):p.add_argument('--'+arg,type=Path,required=True)
 p.add_argument('--append',action='store_true')
 scan(p.parse_args())

