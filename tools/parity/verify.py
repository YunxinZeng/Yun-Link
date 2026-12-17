"""Run against the actual generated tree and APK. Fails closed on unproven behavior."""
from scan import *
import zipfile
flags='located adapted ui live compiled ran automated device compared'.split()
def verify_lock():
 lock=doc/'feature-baseline.jsonl';pieces=lock.read_bytes().splitlines(True);history=rows(doc/'baseline-history.jsonl')
 assert history[0]['sha256']=='9ec47cd3f38f58c83187e105e1d1acabb365fd7ebc93a5be8e941ca5041ecde0' and history[0]['n']==1475
 prev=0
 for h in history:
  assert h['n']>prev and sha(b''.join(pieces[:h['n']]))==h['sha256'],'baseline changed'
  prev=h['n']
 assert prev==len(pieces)
 items=rows(lock);assert len(set(x['id'] for x in items))==len(items)
 return {x['id']:x for x in items}
def inspect_tree(client,apk,features):
 findings=[]
 def issue(category,site,detail):findings.append([category,site,detail])
 pref=prefs(client);java=client/'app/src/main/java'
 desk=root/'AndroidDesk-VPlus'
 src={p.name:read(p) for p in walk(java) if p.suffix in ('.kt','.java')}
 owned={p.name:read(p) for p in walk(desk) if p.suffix in ('.kt','.java','.py') and 'JavaWebSocket' not in p.parts}
 screen=src.get('StreamSettings.kt','')
 for name,s in owned.items():
  if name.endswith(('.java','.kt')) and src.get(name)!=s:issue('generated-drift',name,'应用树与维护源码不同')
  for i,line in enumerate(s.splitlines(),1):
   if rx['suspect'].search(line) or re.search(r'\breturn\s+(?:null|false)\s*;?\s*}',line):issue('review-stub',f'{name}:{i}',line.strip()[:150])
   if re.search(r'isVisible\s*=\s*false|\.enabled\s*=\s*false|removePreference|isEnabled\s*=\s*false|\.visibility\s*=\s*View.GONE',line):issue('review-hidden',f'{name}:{i}',line.strip()[:150])
 manifest=read(client/'app/src/main/AndroidManifest.xml')
 production='\n'.join(s for name,s in src.items() if name.startswith(('Desk','MainActivity')))
 allcode='\n'.join(src.values())
 for name,s in owned.items():
  if name.endswith('.kt'):
   for sym in re.findall(r'^(?:internal )?(?:class|object)\s+(\w+)',s,re.M):
    if len(re.findall(r'\b'+sym+r'\b',allcode+manifest))<=1:issue('no-reference',name,sym)
 adapter='DeskSettings' in screen and 'StreamSettings::class.java' in production and 'R.xml.preferences' in screen
 for id,x in features.items():
  if id.startswith('V.pref.'):
   k=id[7:]
   if k not in pref:issue('missing-config',id,k);continue
   if pref[k]['fields']!=x['contract']['fields'] or pref[k]['kind']!=x['contract']['kind']:issue('contract-drift',id,'选项、范围、默认值、类型或依赖变化')
   if '"'+k+'"' not in production and not adapter:issue('no-ui-path',id,k)
   if '"'+k+'"' not in allcode:issue('no-literal-consumer',id,'需要追踪动态绑定')
   if re.search(r'"'+re.escape(k)+r'"\)[?!.\s]+isVisible\s*=\s*false',screen):issue('hidden',id,k)
  elif id.startswith('V.quick.') and '"'+id[8:]+'"' not in src.get('StreamAction.kt',''):issue('missing-action',id,'未注册')
  elif id.startswith('V.menu.') and id[7:] not in src.get('GameMenu.kt',''):issue('missing-action',id,'未找到菜单项')
  elif id.startswith('V.case.') and x['source'].split('/')[-1] not in src:issue('missing-owner',id,x['source'])
 for path,size,digest in rows(audit/'files.jsonl'):
  if not path.startswith('V/') or '/build/' in path:continue
  p=client/path[2:]
  if not p.exists():issue('missing-source',path,'未进入构建树')
  elif p.suffix in ('.kt','.java','.xml','.c','.cpp','.h','.gradle') and sha(p.read_bytes())!=digest:
   issue('review-diff',path,'修改过的上游实现，需运行对照')
 if "['arm64-v8a', 'armeabi-v7a']" not in read(client/'app/build.gradle'):issue('abi','app','缺少 armeabi-v7a')
 if '24..240' in src.get('DeskHome.kt',''):issue('range','list_fps','自定义硬编码 24..240，上游根据设备生成列表')
 if 'PcView::class.java' in production or 'AppView::class.java' in production:issue('review-shell','navigation','审计是否直接打开原版页面')
 if apk:
  with zipfile.ZipFile(apk) as z:names=z.namelist()
  with zipfile.ZipFile(args.original) as z:expected={x for x in z.namelist() if x.startswith('lib/') and x.endswith('.so')}
  for name in sorted(expected-set(names)):issue('missing-native',name,'APK 缺库')
 return findings
def report(client,apk,strict):
 features=verify_lock();findings=inspect_tree(client,apk,features)
 ledger=doc/'evidence.jsonl';entries=rows(ledger)
 for i,x in features.items():
  x['status']={k:k=='located' for k in flags};x['status']['issue']=False;x['defects']=[];x['blocked']=[];x['evidence']=[]
 for e in entries:
  if not e.get('active',True):continue
  file=doc/e['file'];assert file.is_file() and sha(file.read_bytes())==e['sha256'],file
  for i in e['ids']:
   x=features[i];x['evidence'].append(e['file'])
   for k in e['pass']:
    assert k in flags[1:]
    if k in ('ran','live','device','compared','automated'):
     assert e.get('apk') and apk and e['apk']==digest_apk and e.get('test'),i
    x['status'][k]=True
   for k in ('defects','blocked'):
    if e.get(k):x[k].append(e[k]);x['status']['issue']=True
 for id,x in features.items():
  s=x['status']
  if s['device'] or s['compared']:assert s['ran']
  if s['ran']:assert s['live'] and s['compiled']
  if s['ui'] and not s['live']:findings.append(['ui-without-runtime',id,'待验证真实调用'])
  if s['adapted'] and not s['ui']:findings.append(['unbound',id,'无自主界面证据'])
  if not s['adapted']:findings.append(['no-port-evidence',id,x['source']])
  if s['adapted'] and not s['live']:findings.append(['no-call-evidence',id,'未证明实际调用'])
  if id.startswith('V.pref.') and not x.get('persistence'):findings.append(['persistence-unverified',id,'需重启后比对保存值'])
  x['accepted']=all(s[k] for k in flags) and not s['issue']
 lines(audit/'findings.jsonl',findings)
 n=len(features);values=list(features.values());total={k:sum(x['status'][k] for x in values) for k in flags}
 total.update(total=n,missing=n-total['adapted'],accepted=sum(x['accepted'] for x in values),defects=sum(bool(x['defects'])for x in values),blocked=sum(bool(x['blocked'])for x in values))
 total['rates']={k:round(100*total[k]/n,2) for k in ('adapted','ui','ran','device')}
 write(doc/'feature-parity.json',js(dict(version=1,scope='provisional',totals=total,features=values)))
 title='已登记上游验收项（总数下限）|源码适配|自主 UI|真实调用|构建|运行通过|自动化|真机|原版对照|仍缺移植证据|缺陷项|外部受限|全项通过'
 summary='|'+title+'|\n|'+'---|'*13+'\n|'+'|'.join(str(total[k]) for k in 'total adapted ui live compiled ran automated device compared missing defects blocked accepted'.split())+'|\n\n'
 summary+='源码覆盖 %.2f%%，自主界面覆盖 %.2f%%，运行通过率 %.2f%%，真机覆盖 %.2f%%。'%tuple(total['rates'].values())
 summary+='\n\n分母为锁定清单，含独立选项、主机接口和行为。缺失按没有源码适配证据计，含未经审核的既有实现。缺陷与阻塞可重叠，未知不计通过。静态信号仍需语义复核，最终总数未定。\n\n'
 caseTable='|ID|验收项|01–10|来源|证据与限制|\n|---|---|---|---|---|\n'
 remain=[]
 for x in values:
  s=x['status'];bits=''.join('1' if s[k] else '0' for k in flags+['issue'])
  note=' '.join(x['defects']+x['blocked']+x['evidence'])
  caseTable+='|'+ '|'.join(str(v).replace('|','\\|').replace('\n',' ')for v in (x['id'],x['title'],'\u0060'+bits+'\u0060',x['source'],note))+'|\n'
  if not x['accepted']:remain.append('- [ ] '+x['id']+' '+x['title']+' · '+next((k for k in flags if not s[k]),'issue')+' '+note)
 write(doc/'FEATURE_PARITY.md','# AndroidDesk 逐项对照\n\n'+summary+'位序依次为定位、适配、UI、调用、编译、运行、自动化、真机、原版对照、缺陷或限制。1 为有证据，第十位为 1 时禁止通过。行为条目的来源是核查入口，预期尚需实测。\n\n'+caseTable)
 write(root/'REMAINING_FEATURES.md','# 剩余验收任务\n\n'+summary+'每行标出首个缺失维度。其他未通过维度见完整矩阵。\n\n'+'\n'.join(remain)+'\n')
 categories=collections.Counter(x[0]for x in findings)
 info=load(audit/'signals.json');groups=collections.Counter(x['id'].split('.')[1]for x in values)
 write(doc/'UPSTREAM_FEATURE_BASELINE.md','# 上游基线与扫描边界\n\n'+summary+read(doc/'scope.md')+'\n\n## 已登记项目按来源划分\n\n'+'\n'.join(f'- {k} {v}'for k,v in sorted(groups.items()))+'\n\n## 代码信号（行命中数，不能等同功能数）\n\n'+'\n'.join(f'- {k} {v}'for k,v in info.items())+'\n')
 write(doc/'FEATURE_TEST_REPORT.md','# 测试记录\n\n'+summary+read(doc/'runs.md')+'\n\n## 静态与证据检查\n\n'+'\n'.join(f'- {k} {v}'for k,v in categories.items())+'\n\n逐条结果在 audit/findings.jsonl。静态警告不直接定性为产品缺陷。\n')
 write(root/'DEVELOPMENT_PROGRESS.md','# 开发记录 · 未验收\n\n'+summary+read(doc/'progress.md'))
 print(js(total));print(js(categories))
 if strict and (total['accepted']!=n or findings):raise SystemExit(2)
if __name__=='__main__':
 p=argparse.ArgumentParser()
 p.add_argument('client',type=Path);p.add_argument('--apk',type=Path);p.add_argument('--original',type=Path);p.add_argument('--strict',action='store_true')
 args=p.parse_args();digest_apk=sha(args.apk.read_bytes())if args.apk else None
 report(args.client,args.apk,args.strict)

