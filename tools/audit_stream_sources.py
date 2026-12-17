"""Map actual compiler products back to the two locked source trees, never infer execution."""
from pathlib import Path
from collections import Counter,defaultdict
import sys, os, json, hashlib, re, csv, zipfile
repo=Path(__file__).resolve().parents[1]
ws,base,tree,out=map(Path,sys.argv[1:5])
report=repo/'docs/host-audit'
report.mkdir(exist_ok=True)
def sha(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def write(name,rows):
    with (report/name).open('w',newline='',encoding='utf-8-sig') as f:
        csv.writer(f).writerows(rows)
def sourcefile(b):
    if b[:4]!=b'\xca\xfe\xba\xbe':return
    u=lambda p:int.from_bytes(b[p:p+2],'big')
    idx=1;p=10;pool={}
    while idx<u(8):
        kind=b[p];p+=1
        if kind==1:
            n=u(p);p+=2;pool[idx]=b[p:p+n].decode('utf-8','replace');p+=n
        else:
            p+={3:4,4:4,5:8,6:8,7:2,8:2,9:4,10:4,11:4,12:4,15:3,16:2,17:4,18:4,19:2,20:2}[kind]
            if kind in (5,6):idx+=1
        idx+=1
    p+=6;p+=2+u(p)*2
    for _ in range(2):
        n=u(p);p+=2
        for i in range(n):
            p+=6;m=u(p);p+=2
            for j in range(m):p+=6+int.from_bytes(b[p+2:p+6],'big')
    n=u(p);p+=2
    for _ in range(n):
        if pool.get(u(p))=='SourceFile':return pool[u(p+6)]
        p+=6+int.from_bytes(b[p+2:p+6],'big')
def rel(f):return f.relative_to(tree).as_posix()
def classify(f):
    src=base/rel(f)
    if not src.is_file():return 'AndroidDesk/other'
    if src.read_bytes()==f.read_bytes():return 'original'
    if src.read_bytes().replace(b'\r\n',b'\n')==f.read_bytes().replace(b'\r\n',b'\n'):return 'line endings'
    return 'edited'
outputs=defaultdict(list);candidates=defaultdict(list);unmapped=[]
for module in ['app','framegen','pyrowave-runtime','usbip-backend']:
    m=tree/module
    for f in (m/'src').rglob('*'):
        if f.suffix not in ('.kt','.java') or f.relative_to(m/'src').parts[0] not in ('main','nonRoot','debug'):continue
        pkg=re.search(r'(?m)^\s*package\s+([\w.]+)',f.read_text(encoding='utf-8-sig',errors='replace'))
        if pkg:candidates[(module,pkg[1],f.name)].append(f)
    for root in list((m/'build/tmp/kotlin-classes').glob('*'))+list((m/'build/intermediates/javac').glob('*/*/classes')):
        for f in root.rglob('*.class'):
            name=sourcefile(f.read_bytes())
            if not name:continue
            key=(module,'.'.join(f.parent.relative_to(root).parts),name)
            if len(candidates[key])==1:outputs[candidates[key][0]].append(f)
            else:unmapped.append((rel(f),name))
    for f in (m/'build/intermediates/cxx').rglob('*.o.d'):
        obj=f.with_suffix('')
        names=re.findall(r'(?i)W:/core1/([^ \n\\]+\.(?:cpp|c|cc|cxx))\s',f.read_text(encoding='utf8',errors='replace').replace('\\','/'))
        if obj.exists() and names and (tree/names[0]).is_file():outputs[tree/names[0]].append(obj)
    for db in (m/'.cxx').glob('*/*/*/compile_commands.json'):
        if 'tools' in db.parts:continue
        for j in json.loads(db.read_bytes()):
            f=Path(j['file'])
            match=re.search(r' -o (?:"([^"]+)"|(\S+)) ',j['command'])
            if not match or not f.is_relative_to(tree) or '.cxx' in f.parts:continue
            obj=Path(j['directory'])/(match[1] or match[2])
            if f.is_file() and obj.is_file():outputs[f].append(obj)
counts=Counter();rows=[['origin','type','source','original SHA256','compiled source SHA256','compiler output','output SHA256','all outputs']]
for f,art in sorted(outputs.items()):
    c=classify(f);kind='JVM' if f.suffix in ('.kt','.java') else 'NDK'
    counts[(c,kind)]+=1
    obj=min(art,key=lambda p:len(str(p)))
    rows.append([c,kind,rel(f),sha(base/rel(f)) if (base/rel(f)).exists() else '',sha(f),rel(obj),sha(obj),' | '.join(map(rel,art))])
write('android-compiled.csv',rows)
write('android-unmatched.csv',[['class','SourceFile']]+unmapped)
print('Android',counts,'unmatched class files',len(unmapped))
print('changed',[Path(r[2]).name for r in rows if r[0]=='edited'][:32])
apk=tree/'app/build/outputs/apk/nonRoot/debug/app-nonRoot-debug.apk'
with zipfile.ZipFile(apk) as z:write('apk-native.csv',[['APK','entry','sha256']]+[[apk.name,n,hashlib.sha256(z.read(n)).hexdigest()] for n in z.namelist() if n.endswith('.so')])
core=repo/'源码/Native/Foundation'
includes=defaultdict(set);unit=None
for line in (out/'include.log').read_text(encoding='utf-8-sig').splitlines():
    if re.fullmatch(r'[\w_]+\.cpp',line):unit=line
    elif unit and str(core) in line:
        path=Path(os.path.normpath(line[line.index(str(core)):].strip()))
        if path.is_file():includes[path].add(unit)
assert sha(out/'bin/DeskMedia.dll')==sha(out/'audit/DeskMedia.dll')
for f in core.rglob('*.cpp'):
    if f.name in set().union(*includes.values()):includes[f].add('translation unit')
rows=[['origin','upstream file','local file','sha256','translation units / MSVC showIncludes']]
counts=Counter()
for f,parents in sorted(includes.items()):
    local=f.relative_to(core).as_posix()
    src=ws/'source'/local
    if not src.is_file() and local.startswith('src/'):origin='host adapter'
    elif not src.is_file():origin='dependency'
    elif src.read_bytes()==f.read_bytes():origin='original'
    else:origin='adapted/extracted'
    if f.suffix=='.cpp':counts[origin]+=1
    rows.append([origin,local if src.is_file() else '',f.relative_to(repo).as_posix(),sha(f),' | '.join(sorted(parents))])
write('windows-compiled.csv',rows)
print('Windows cpp',counts,[(r[1],r[0]) for r in rows if r[2].endswith('.cpp')])
print('MSVC /showIncludes rebuild matches',sha(out/'audit/DeskMedia.dll'))
print('APK',sha(apk))
