"""In-memory bitstream verification. No desktop images or packets written to disk."""
import ctypes as C, time, sys, json, hashlib, pathlib
from ctypes import wintypes as W
import av
dll=pathlib.Path(sys.argv[1]).resolve()
media=C.WinDLL(str(dll))
assert media.DeskCoreVersion()==1
user=C.WinDLL("user32")
user.SetProcessDpiAwarenessContext(C.c_void_p(-4))
def require(hr):
    if hr<0:raise RuntimeError('HRESULT=%08x'%(hr&0xffffffff))
def run(codec,source,w=3440,h=1440,fps=165,kbps=85000,seconds=3.4):
    handle=C.c_void_p()
    stats=(C.c_uint64*12)()
    buf=C.create_string_buffer(16*1024*1024)
    kind=['h264','hevc','av1'][codec]
    ctx=av.CodecContext.create(kind if codec!=2 else 'libdav1d','r')
    ctx.thread_count=2
    require(media.DeskOpenVideoV1(C.byref(handle),w,h,fps,kbps,codec,source,None))
    try:
        require(media.DeskMetricsV1(handle,stats,12))
        total=frames=0
        sizes=set()
        start=time.perf_counter()
        due=start
        while time.perf_counter()-start<seconds:
            if due>time.perf_counter():time.sleep(max(0,due-time.perf_counter()))
            due=max(due+1/fps,time.perf_counter())
            n=media.ReadMedia(handle,0,buf,len(buf))
            require(n)
            if n:
                total+=n;frames+=1
                if not sizes:
                    for f in ctx.decode(av.Packet(buf[:n])):sizes.add((f.width,f.height))
        dt=time.perf_counter()-start
        require(media.DeskMetricsV1(handle,stats,12))
        assert total==stats[10] and frames==stats[9] and (w,h) in sizes, (frames,sizes)
        report=dict(codec=kind,capture=['auto','DXGI','WGC'][stats[7]],sdk=stats[8],source=list(stats[:2]),
                    configured=list(stats[2:6]),decoded=list(sizes),frames=frames,esBytes=total,seconds=round(dt,4),
                    measuredFps=round(frames/dt,3),esMbps=round(total*8/1e6/dt,4),esKbps2s=stats[11])
        require(media.DeskRateV1(handle,42000))
        require(media.DeskMetricsV1(handle,stats,12))
        assert stats[5]==42000
        report['reconfiguredKbps']=stats[5]
        return report
    finally:require(media.EndMedia(handle,0))
print(json.dumps({'dll':dll.name,'sha256':hashlib.sha256(dll.read_bytes()).hexdigest(),'primary':[user.GetSystemMetrics(0),user.GetSystemMetrics(1),media.DesktopHz()]}),flush=True)
errors=0
for src,fmt in ((1,0),(2,0),(0,1),(0,2)):
    try:print(json.dumps(run(fmt,src)),flush=True)
    except Exception as e:
        print(json.dumps(dict(codec=fmt,capture=src,error=str(e))),flush=True);errors+=1
sys.exit(errors)
