"""Build LinkDesk's scrcpy 5.0.1 input adapter. No APK is installed.
Uses upstream's build_without_gradle approach and SDK 36. Output stays in build directory.
"""
import argparse, hashlib, os, pathlib, shutil, subprocess, zipfile
P = pathlib.Path
ROOT = P(__file__).resolve().parents[1]
MOD = ROOT / '源码' / 'Mirror'
HASH = '79cd9d6eaf874f41cbff081014ddc15a4e4a3e156c7b338dd199b3bcb701302d'

def verify(path, value):
    if hashlib.sha256(path.read_bytes()).hexdigest() != value:
        raise ValueError('unexpected upstream input: ' + path.name)

def patch(path, old, new):
    src = path.read_text('utf-8')
    if src.count(old) != 1:
        raise ValueError(f'upstream changed in {path.name}: {old[:48]}')
    path.write_text(src.replace(old,new), encoding='utf-8')

def command(*args,cwd=None):
    subprocess.run([str(a) for a in args],check=True,cwd=cwd)

def server(src,work,out):
    java = P(os.environ['JAVA_HOME']) / 'bin'
    sdk = P(os.environ['ANDROID_HOME'])
    bt = sdk / 'build-tools' / '36.0.0'
    platform = sdk / 'platforms' / 'android-36'
    gen, classes = work/'gen',work/'classes'
    gen.mkdir()
    classes.mkdir()
    main = src/'server/src/main'
    d = main / 'java/com/genymobile/scrcpy'
    (d/'BuildConfig.java').write_text('package com.genymobile.scrcpy; public final class BuildConfig { public static final boolean DEBUG=false; public static final String VERSION_NAME="5.0.1"; }\n', encoding='utf8')
    patch(d/'control/Controller.java','                        injectText(msg.getText());',
        '''                        // LinkDesk: committed SDL text only. Keep navigation, shortcuts and pointer on scrcpy.
                        if (!com.genymobile.scrcpy.DeskText.commit(msg.getText(), getActionDisplayId())) {
                            injectText(msg.getText());
                        }''')
    patch(d/'control/Controller.java','Ln.w("Could not inject char u+" + String.format("%04x", (int) c));',
          'Ln.w("Unsupported key in SDK input mode");')
    patch(d/'wrappers/ClipboardManager.java','    public CharSequence getText() {',
          '    public android.content.ClipboardManager system() { return manager; }\n\n    public CharSequence getText() {')
    patch(d/'Server.java','    private static void prepareMainLooper() {','    static void prepareMainLooper() {')
    # ContentResolver needs an unstable handle for image streams. Release every
    # temporary provider with the exact Binder token used to acquire it.
    patch(d/'wrappers/ActivityManager.java','    void removeContentProviderExternal(', '    public void removeContentProviderExternal(')
    fake=d/'FakeContext.java'
    patch(fake,'return ServiceManager.getActivityManager().getContentProviderExternal(name, new Binder());', """return acquireExternal(name);
        }
        private final java.util.IdentityHashMap<IContentProvider, java.util.ArrayDeque<android.util.Pair<String,Binder>>> leases = new java.util.IdentityHashMap<>();
        private synchronized IContentProvider acquireExternal(String name) {
            Binder token=new Binder();
            IContentProvider p=ServiceManager.getActivityManager().getContentProviderExternal(name,token);
            if(p!=null){
                if(!leases.containsKey(p))leases.put(p,new java.util.ArrayDeque<>());
                leases.get(p).add(new android.util.Pair<>(name,token));
            }
            return p;
        }
        private synchronized boolean releaseExternal(IContentProvider p) {
            if(!leases.containsKey(p))return false;
            android.util.Pair<String,Binder> pair=leases.get(p).remove();
            if(leases.get(p).isEmpty())leases.remove(p);
            ServiceManager.getActivityManager().removeContentProviderExternal(pair.first,pair.second);
            return true;""")
    for name in ('releaseProvider','releaseUnstableProvider'):
        prefix='public boolean '+name+'(IContentProvider icp) {\n            return '
        patch(fake,prefix+'false;',prefix+'releaseExternal(icp);')
    prefix='protected IContentProvider acquireUnstableProvider(Context c, String name) {\n            return '
    patch(fake,prefix+'null;',prefix+'acquireExternal(name);')
    for file in MOD.glob('*.java'):
        shutil.copyfile(file, d/file.name)
    for aidl in ['android/content/IOnPrimaryClipChangedListener.aidl','android/view/IDisplayWindowListener.aidl']:
        command(bt/'aidl.exe',f'-o{gen}',f'-I{main / "aidl"}',f'-p{platform / "framework.aidl"}',main/'aidl'/aidl,cwd=main/'aidl')
    args = work/'sources.txt'
    args.write_text('\n'.join('"'+p.as_posix()+'"' for folder in (gen,main/'java') for p in folder.rglob('*.java')),encoding='utf8')
    command(java/'javac.exe','-encoding','UTF-8','-bootclasspath',platform/'android.jar','-cp',bt/'core-lambda-stubs.jar','-d',classes,'-source','8','-target','8','@'+str(args))
    command(java/'jar.exe','cf',work/'classes.jar','-C',classes,'.')
    command(java/'java.exe','-cp',bt/'lib/d8.jar','com.android.tools.r8.D8','--min-api','21','--lib',platform/'android.jar','--output',work/'server.zip',work/'classes.jar')
    shutil.copyfile(work/'server.zip',out/'linkdesk-server')
    print('linkdesk-server',hashlib.sha256((out/'linkdesk-server').read_bytes()).hexdigest())

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('deps',type=P)
    parser.add_argument('out',type=P)
    parser.add_argument('--client',action='store_true')
    args=parser.parse_args()
    deps,out=args.deps.absolute(),args.out.absolute()
    out.mkdir(parents=True,exist_ok=True)
    verify(deps/'scrcpy.zip',HASH)
    # New, short build directory, no reused intermediates.
    import tempfile
    with tempfile.TemporaryDirectory(dir=deps,prefix='sc-') as name:
        work=P(name)
        with zipfile.ZipFile(deps/'scrcpy.zip') as z:
            z.extractall(work)
        src=work/'scrcpy-5.0.1'
        if args.client:
            from mirror_client import client
            client(src,work,out,deps)
        else:
            server(src,work,out)
        shutil.copyfile(src/'LICENSE',out/'scrcpy-LICENSE.txt')
if __name__=='__main__':
    main()
