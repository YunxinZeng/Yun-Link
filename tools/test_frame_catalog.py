"""Offline inspection of the shipped handset catalog, through the shipped SDL."""
from pathlib import Path
import ctypes as c
import hashlib,json,sys

class Surface(c.Structure):
    _fields_=[('flags',c.c_uint32),('pixel_format',c.c_uint32),('w',c.c_int),('h',c.c_int),('pitch',c.c_int),('pixels',c.c_void_p)]

def verify(folder,drawn=False):
    sdl=c.CDLL(str(folder/'Screen control miracast/SDL3.dll'))
    sdl.SDL_LoadPNG.argtypes=[c.c_char_p]
    sdl.SDL_LoadPNG.restype=c.POINTER(Surface)
    sdl.SDL_DestroySurface.argtypes=[c.POINTER(Surface)]
    sdl.SDL_DestroySurface.restype=None
    sdl.SDL_ReadSurfacePixel.argtypes=[c.POINTER(Surface),c.c_int,c.c_int]+[c.POINTER(c.c_uint8)]*4
    sdl.SDL_ReadSurfacePixel.restype=c.c_bool
    root=folder/'Apple/Frames'
    sources=json.loads(Path(__file__).with_name('apple-frames.lock.json').read_bytes())
    for path,digest in sources['frames'].items():
        if drawn and path.endswith('.png'):continue
        local=root/Path(path).name
        if hashlib.sha256(local.read_bytes()).hexdigest()!=digest:raise ValueError(local.name)
    catalog=json.loads((root/'apple-device-frames.json').read_bytes())
    rows=[entry for parent in catalog['frames'] for entry in (parent,*parent.get('displayModes',[])) if entry['id'].startswith('iphone')]
    seen=set()
    for row in rows:
        for variant in row.get('colors') or [{'assetId':row['id']}]:
            combined={**row,**variant}
            name=combined['assetId']
            fw,fh,x,y,w,h=(combined[k] for k in ('frameWidth','frameHeight','screenX','screenY','screenWidth','screenHeight'))
            if min(x,y)<0 or w<=0 or h<=0 or x+w>fw or y+h>fh:raise ValueError(name+' invalid bounds')
            for suffix in ('','-screen'):
                path=root/(name+suffix+'.png')
                surface=sdl.SDL_LoadPNG(str(path).encode())
                if not surface:raise RuntimeError(path.name+' decode failed')
                try:
                    if (surface.contents.w,surface.contents.h)!=(fw,fh):raise ValueError(path.name+' size mismatch')
                    if suffix:
                        values=[c.c_uint8() for _ in range(4)]
                        ok=sdl.SDL_ReadSurfacePixel(surface,x+w//2,y+h//2,*(c.byref(v) for v in values))
                        if not ok or values[0].value<128:raise ValueError(path.name+' missing active screen center')
                finally:sdl.SDL_DestroySurface(surface)
            seen.add(name)
    print('Verified',('public vector build' if drawn else str(len(sources['frames']))+' pinned inputs'),len(rows),'iPhone layouts,',len(seen),'housing and mask pairs decoded with SDL')
if __name__=='__main__':verify(Path(sys.argv[1]).absolute(),'--drawn' in sys.argv[2:])
