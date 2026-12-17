"""Foundation videoBroadcastThread through RS encoding. Local frame check only."""
from pathlib import Path
import hashlib,json

def extract(root, blobs, put):
    def lines(path):
        b=(root/path).read_bytes()
        h=hashlib.sha1(b'blob %d\0'%len(b)+b).hexdigest()
        assert h==blobs[path]
        return lambda a,z:''.join(b.decode().splitlines(True)[a-1:z])
    s=lines('src/stream.cpp')
    udp=lines('src/platform/datagram_send.h')
    rtsp=lines('src/rtsp.cpp')
    common=root/'third-party/moonlight-common-c/src/Video.h'
    lock=json.loads(Path(__file__).with_name('shards.lock.json').read_bytes())
    for path,sha in lock.items():
        raw=(root/path).read_bytes()
        assert sha==hashlib.sha256(raw).hexdigest(),path
        if path.startswith('third-party/nanors/'):
            put(path.removeprefix('third-party/'),raw,path,sha,False)
    assert blobs['third-party/nanors']=='57ee5e921bd5047bca7ad377b181b7c28ea09731'
    assert blobs['third-party/moonlight-common-c']=='0bebe7a182f68e9d1722136d5144c14afc46702e'
    v=''.join(common.read_text().splitlines(True)[19:48])
    note='// SPDX-License-Identifier: GPL-3.0-only\n// Foundation and moonlight-common-c excerpts. See tools/import_shards.py.\n'
    # Reuse the audited ANNOUNCE slice with two more fields. No changes to HostCheck.
    old=Path(__file__).resolve().parents[1]/'源码/Native/Host/src/rtsp.cpp'
    assert hashlib.sha256(old.read_bytes()).hexdigest()=='d47b50bc38182d637ea126da3d8c3c617025d7a28cdee71207a547826541432e'
    a=old.read_text('utf8').replace('../moonlight-common-c/','moonlight-common-c/').replace('int ceiling) {','int ceiling,int &packetsize,int &minRequiredFecPackets) {')
    a=a.replace('      const int channels =',rtsp(1960,1961).replace('config.','')+'      const int channels =')
    a='#include "DeskBinding.h"\n#include "src/rtsp.h"\n#include "src/stream.h"\n'+a
    a=a.replace('int &minRequiredFecPackets) {','int &minRequiredFecPackets, stream::config_t& config) {')
    a=a.replace('      const auto fec_summary',rtsp(1853,1853)+rtsp(1959,1959)+rtsp(1962,1962)+rtsp(1985,1985)+'      const auto fec_summary')
    a=a.replace('    maximumBitrateKbps =','    config.audio.channels=channels;config.audio.high_quality=high_quality;\n    maximumBitrateKbps =')
    a=a.replace('      fec_control->initialize','      config.fec_control=fec_control;\n      fec_control->initialize')
    put('src/announce.cpp' ,(note+a).encode(),'src/rtsp.cpp',blobs['src/rtsp.cpp'],True)
    # Local use of Foundation payload assembly and fec::encode. No RTP socket or fake PLAY.
    x=note+'''#include "src/utility.h"
#include "src/streaming/fec.h"
#include "nanors/rs.h"
#include "ShardCheck.h"
#include <boost/endian/arithmetic.hpp>
#include <algorithm>
#include <cstring>
#include <vector>
'''+udp(11,26)+'''
}
namespace stream {
'''+s(244,245)+v+s(246,287)+'''
#pragma pack(pop)
'''+s(1281,1386)+s(1395,1433)+'''
}
namespace desk {
  using namespace stream;
  bool check_shards(std::string_view payload, ShardCheck &stats) {
    const int packetsize=stats.packetSize;
    if (payload.empty() || packetsize<=int(sizeof(NV_VIDEO_PACKET)) || packetsize>65000 ||
        stats.minimum<0 || stats.minimum>255)return false;
    static_assert(sizeof(video_packet_raw_t)==32);
    const bool is_pyrowave=false;
    const std::size_t already_sent=0;
    unsigned fecPercentage=stats.fec;
    const auto encoded_bytes=payload.size();
    constexpr bool prefix=false;
    std::uint16_t lowseq=0;
'''+s(3886,3897)+s(3958,3960)+s(3973,3974)+s(3977,3979)+s(3988,3988)+'''
    if(!layout)return false;
    if(layout->skipped)fecPercentage=0;
'''+s(4006,4007)+'''
    bool direct_usb_frame_failed=false;
'''+s(4050,4074)+s(4078,4078)+'''
              0);
          stats.data+=int(shards.data_shards);
          const int parity=int(shards.size()-shards.data_shards);
          stats.parity+=parity;
          lowseq+=uint16_t(shards.size());
          if(!parity || stats.recovered)return;
          // Fault injection in this in-memory check only. Restore with nanors,
          // using the same erasure API called by V+ RtpVideoQueue.
          const size_t missing=shards.data_shards/2;
          auto target=shards.data(missing);
          const std::vector<char> expected(target,target+blocksize);
          std::memset(target,0,blocksize);
          std::vector<uint8_t> marks(shards.size());
          marks[missing]=1;
          fec::rs_t rs{reed_solomon_new(int(shards.data_shards),parity)};
          if(!rs || reed_solomon_decode(rs.get(),shards.shards_p.begin(),marks.data(),
             int(shards.size()),int(blocksize)) || std::memcmp(target,expected.data(),blocksize)!=0)
             throw std::runtime_error("RS check failed");
          stats.recovered=true;
    });
    return stats.data==int(frame_data) && (!stats.parity || stats.recovered);
  }
}
'''
    x=x.replace('namespace stream {','namespace local_shard_check {').replace('using namespace stream;', 'using namespace local_shard_check;')
    x=x.replace('session->config.packetsize','packetsize').replace('session->config.minRequiredFecPackets','stats.minimum')
    x=x.replace('packet->is_idr()','true').replace('packet->after_ref_frame_invalidation','false').replace('packet->frame_index()', '0')
    x=x.replace('if (next + slice_size > end)', 'if (slice_size > static_cast<size_t>(end-next))')
    x=x.replace('reed_solomon_encode(rs.get(), shards_p.begin(), nr_shards, blocksize);','if(!rs || reed_solomon_encode(rs.get(), shards_p.begin(), int(nr_shards), int(blocksize))) throw std::runtime_error("RS encoder unavailable");')
    x=x.replace('std::begin(payload)','payload.data()').replace('std::end(payload)','(payload.data()+payload.size())')
    paths=['src/stream.cpp','src/platform/datagram_send.h','third-party/moonlight-common-c/src/Video.h']
    put('src/stream_shards.cpp',x.encode(),paths,[blobs.get(p,lock.get(p)) for p in paths],True)
