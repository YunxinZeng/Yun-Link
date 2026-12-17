"""Record MSVC /sourceDependencies, matching objects, Android classes and NDK outputs."""
from pathlib import Path
import sys, csv, json, hashlib, zipfile, xml.etree.ElementTree as ET
repo=Path(__file__).resolve().parents[1]
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()

def record(host, tree, out):
    obj=host/'listener-obj'
    app=tree/'app'
    root=app/'src/main'
    apk=app/'build/outputs/apk/nonRoot/debug/app-nonRoot-debug.apk'
    out.mkdir(parents=True,exist_ok=True)
    def write(name,cols,rows):
        with (out/name).open('w',encoding='utf8',newline='') as f:
            csv.writer(f,lineterminator='\n').writerows([cols,*rows])
    link=(obj/'link.rsp').read_text('utf16').lower().splitlines()
    units=[];inc=[]
    for dep in sorted((obj/'deps').glob('*.json')):
        data=json.loads(dep.read_text('utf-8-sig'))['Data']
        p=Path(data['Source'])
        o=obj/(p.stem+'.obj')
        if o.name.lower() not in link:raise ValueError(o.name)
        units.append((p.relative_to(repo).as_posix(),sha(p),o.name,sha(o),sha(dep)))
        for value in data['Includes']:
            h=Path(value)
            for origin in (repo,obj):
                if h.is_relative_to(origin):
                    inc.append((o.name,h.relative_to(origin).as_posix(),sha(h)))
                    break
    for dep in sorted(obj.glob('*.d')):
        records=[Path(x.strip().rstrip('\\').strip().replace('\\ ',' ')) for x in dep.read_text('utf8').splitlines()[1:]]
        p=records[0];o=dep.with_suffix('.obj')
        units.append((p.relative_to(repo).as_posix(),sha(p),o.name,sha(o),sha(dep)))
        inc.extend((o.name,h.relative_to(repo).as_posix(),sha(h)) for h in records[1:] if h.is_relative_to(repo))
    if sorted(r[2].lower() for r in units)!=sorted(x for x in link if x.endswith('.obj')):
        raise ValueError('Link trace incomplete')
    write('windows-units.csv',['source','sha256','object','object_sha256','deps_sha256'],units)
    write('windows-includes.csv',['object','included','sha256'],inc)
    classes=app/'build/tmp/kotlin-classes/nonRootDebug'
    java=app/'build/intermediates/javac/nonRootDebug/compileNonRootDebugJavaWithJavac/classes'
    rows=[]
    for src in sorted((root/'java').rglob('*')):
        if src.suffix not in ('.kt','.java'):continue
        rel=src.relative_to(root/'java')
        candidates=[(classes if src.suffix=='.kt' else java)/rel.with_suffix('.class'),classes/rel.parent/(src.stem+'Kt.class')]
        cls=next((c for c in candidates if c.is_file()),None)
        if cls:rows.append((rel.as_posix(),sha(src),cls.name,sha(cls)))
    write('android-classes.csv',['source','sha256','matching_class','class_sha256'],rows)
    objs=[]
    for p in sorted((app/'build/intermediates/cxx').glob('Debug/*/obj/local/*/objs-debug/moonlight-core/**/*.o')):
        rel=p.relative_to(next(d for d in p.parents if d.name=='moonlight-core'))
        cpp=next((c for c in [(root/'jni/moonlight-core'/rel).with_suffix(ext) for ext in ('.c','.cpp','.cc')] if c.is_file()),None)
        objs.append((p.relative_to(app/'build/intermediates/cxx').as_posix(),sha(p),cpp.relative_to(root).as_posix() if cpp else '',sha(cpp) if cpp else ''))
    write('android-ndk.csv',['object','sha256','matching_source','source_sha256'],objs)
    with zipfile.ZipFile(apk) as z:
        write('apk-payload.csv',['entry','sha256'],[(n,hashlib.sha256(z.read(n)).hexdigest()) for n in sorted(z.namelist()) if n.endswith(('.so','.dex'))])
    suites=[ET.parse(p).getroot() for p in (app/'build/test-results/testNonRootDebugUnitTest').glob('*.xml')]
    result=dict(windows_units=len(units),includes=len(inc),class_matches=len(rows),ndk_objects=len(objs),ndk_matches=sum(bool(x[2]) for x in objs),
        suites=len(suites),unit_tests={k:sum(int(x.get(k,0)) for x in suites) for k in ('tests','skipped','errors','failures')},
        products={p.name:sha(p) for p in [*sorted(host.glob('*.exe')),*sorted(host.glob('*.dll')),apk]},map_sha256=sha(obj/'AndroidDesk.Host.map'))
    (out/'build.json').write_bytes((json.dumps(result,ensure_ascii=False,indent=2)+'\n').encode())
    print(result)
if __name__=='__main__':record(*map(Path,sys.argv[1:]))
