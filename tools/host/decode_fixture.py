"""Inspect only the synthetic output from -HostCheck with an independent FFmpeg decoder."""
from pathlib import Path
import av, sys
out=Path(sys.argv[1])
print('PyAV',av.__version__,'libavcodec',av.library_versions['libavcodec'])
for name,decoder in (('h264','h264'),('hevc','hevc'),('av1','libdav1d')):
    data=(out/('synthetic.'+name)).read_bytes()
    context=av.CodecContext.create(decoder,'r')
    decoded=context.decode(av.Packet(data))+context.decode(None)
    if len(decoded)!=1: raise ValueError((name,len(decoded)))
    frame=decoded[0]
    if not frame.key_frame or frame.is_corrupt or (frame.width,frame.height)!=(3440,1440):
        raise ValueError((name,frame))
    print('PASS',decoder,'synthetic bytes',len(data),'keyframe',frame.width,frame.height,frame.format.name,'single frame only')

