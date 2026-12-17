"""Import selected Foundation components. Verify gitlink and blob IDs before adapting.
Input: directory with fs.tree and source/ and deps/<gitlink-sha>.json, deps/<sha[:12]>/.
No host binaries, state, installers, agent, tray, management server or web assets.
"""
from pathlib import Path
import sys, hashlib, json, re, posixpath
root = Path(sys.argv[1])
dest = Path(__file__).resolve().parents[1]/'源码/Native/Foundation'
pin = '92e8a850158e50b8b78e43c8bb9668b1be7b7a36'
trees = {}
records = {}
def tree(module):
    if module not in trees:
        sha = tree('')['third-party/'+module]['sha'] if module else pin
        j = json.loads((root/('deps/'+sha+'.json' if module else 'fs.tree')).read_bytes())
        assert j['sha'] == sha and not j.get('truncated')
        trees[module] = {e['path']:e for e in j['tree']}
    return trees[module]
def read(p,m=''):
    sha = tree('')['third-party/'+m]['sha'] if m else pin
    folder = root/('deps/'+sha[:12] if m else 'source')
    if m=='build-deps': folder=root/'bd'
    data=(folder/p).read_bytes()
    oid=tree(m)[p]['sha']
    if hashlib.sha1(b'blob %d\0'%len(data)+data).hexdigest()!=oid: raise ValueError(p)
    records[(m+'/' if m else '')+p]=dict(commit=sha,blob=oid,url=tree(m)[p]['url'].split('/git/blobs/')[0].replace('api.github.com/repos','github.com')+'/blob/'+sha+'/'+p)
    return data.decode('utf-8')
def write(p,s):
    f=dest/p
    f.parent.mkdir(parents=True,exist_ok=True)
    f.write_bytes(s.encode('utf-8'))
def extract(path,lines,ns):
    src=read('src/'+path).splitlines()
    txt='\n'.join('\n'.join(src[a-1:b]) for a,b in lines)
    write('src/'+path,'// SPDX-License-Identifier: GPL-3.0-only\n// AndroidDesk excerpt, see sources.json and NOTICE\n#pragma once\n#include <array>\n#include <string>\n#include <utility>\nnamespace '+ns+' {\n'+txt+'\n}\n')
for f in ['NOTICE','LICENSE','src/hdr/dynamic_hdr_selection.cpp','src/hdr/dynamic_hdr_selection.h','src/video_hdr_metadata.h','src/streaming/bitrate.cpp','src/streaming/bitrate.h','src/streaming/measured_bitrate.h']:
    write(f,read(f))
for p in tree(''):
    if not p.startswith('src/nvenc/'):continue
    if tree('')[p]['type']!='blob':continue
    s=read(p)
    s=s.replace('#include <boost/preprocessor/cat.hpp>','#define DESK_JOIN_IMPL(a,b) a##b\n#define DESK_JOIN(a,b) DESK_JOIN_IMPL(a,b)').replace('BOOST_PP_CAT','DESK_JOIN')
    s=s.replace('#include "src/config.h"','').replace('      auto f = stat_trackers::two_digits_after_decimal();','').replace('<< f % ','<< ')
    s=s.replace('logging::min_max_avg_periodic_logger<double> frame_size_logger = { debug, "NvEnc: encoded frame sizes in kB", "" };','').replace('encoder_state.frame_size_logger.collect_and_log(encoded_frame.data.size() / 1000.);','// Counted by DeskMedia at the ABI boundary.')
    if p.endswith('nvenc_dynamic_factory.cpp'):s=s.split('#ifdef BUILD_TESTS')[0]
    if s!=read(p):s='// Adapted for AndroidDesk MSVC build, see sources.json\n'+s
    write(p,s)
for v in ('1100','1200','1300','1301'):
    for h in ('dynlink_cuda.h','nvEncodeAPI.h'):
        p='include/ffnvcodec/'+h
        write('sdk/'+v+'/'+p,read(p,'nvenc-headers/'+v))
for p in ['src/PyrowaveProtocol.h','LICENSE.txt']:
    write('third-party/moonlight-common-c/'+p,read(p,'moonlight-common-c'))
extract('utility.h',[(153,192)],'util')
extract('platform/common.h',[(346,355),(596,627)],'platf')
extract('video.h',[(152,188),(224,224),(234,241)],'video')
extract('video_colorspace.h',[(13,25)],'video')
colors=read('src/video_colorspace.cpp').splitlines()
write('src/video_colorspace.h',(dest/'src/video_colorspace.h').read_text(encoding='utf8')+'\nnamespace video {\n'+'\n'.join(colors[19:34]).replace('  bool\n','  inline bool\n')+'\n}\n')
def avheader(path):
    if (dest/'av'/path).exists():return
    p='dist/Windows-AMD64/include/'+path
    if p not in tree('build-deps'):return
    txt=read(p,'build-deps')
    write('av/'+path,txt)
    for dep in re.findall(r'^\s*#\s*include\s+"([^"]+)"',txt,re.M):
        avheader(dep if dep.startswith('lib') else posixpath.normpath(posixpath.join(posixpath.dirname(path),dep)))
avheader('libavutil/hdr_dynamic_metadata.h')
avheader('libavutil/rational.h')
s=read('src/video_hdr_metadata.cpp').replace('    if (!stats.valid ||','''    // AndroidDesk loads a matching optional libavutil only for HDR10+ serialization.
    static auto av = LoadLibraryExW(L"avutil-60.dll", nullptr, LOAD_LIBRARY_SEARCH_APPLICATION_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
    static auto to = av ? reinterpret_cast<decltype(&av_dynamic_hdr_plus_to_t35)>(GetProcAddress(av,"av_dynamic_hdr_plus_to_t35")) : nullptr;
    static auto from = av ? reinterpret_cast<decltype(&av_dynamic_hdr_plus_from_t35)>(GetProcAddress(av,"av_dynamic_hdr_plus_from_t35")) : nullptr;
    if (!to || !from || !stats.valid ||''').replace('av_dynamic_hdr_plus_to_t35(','to(').replace('av_dynamic_hdr_plus_from_t35(','from(')
write('src/video_hdr_metadata.cpp','#include <Windows.h>\n'+s)
write('sources.json',json.dumps(records,indent=2,sort_keys=True)+'\n')
print(len(records),'verified upstream source blobs')
