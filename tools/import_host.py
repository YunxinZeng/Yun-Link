"""Regenerate just the in-process host sources. No release archive, app or web panel."""
import hashlib, json, sys, re
from pathlib import Path
work = Path(sys.argv[1])
base = Path(__file__).resolve().parents[1] / '源码/Native/Host'
fs = '92e8a850158e50b8b78e43c8bb9668b1be7b7a36'
moon = '0bebe7a182f68e9d1722136d5144c14afc46702e'
records = {}
def blobs(metadata, rev):
    d = json.loads(metadata.read_bytes())
    if d.get('sha') != rev or d['truncated']: raise ValueError(metadata)
    return {e['path']:e['sha'] for e in d['tree']}
trees = {fs:blobs(work/'fs.tree',fs), moon:blobs(work/'deps'/(moon+'.json'),moon)}
if trees[fs]['third-party/moonlight-common-c'] != moon: raise ValueError('gitlink')
def read(name,rev=fs):
    root = work/'source' if rev==fs else work/'deps'/rev[:12]
    b = (root/name).read_bytes()
    if hashlib.sha1(b'blob %d\0'%len(b)+b).hexdigest()!=trees[rev][name]: raise ValueError(name)
    return b
def write(name,rev=fs,adapt=None):
    b = read(name,rev)
    target = name if rev==fs else 'moonlight-common-c/'+name
    out = base/target
    out.parent.mkdir(parents=True,exist_ok=True)
    data = b if adapt is None else ('// SPDX-License-Identifier: GPL-3.0-only\n// AndroidDesk extraction from '+name+' (see sources.json, NOTICE and tools/import_host.py)\n'+adapt).encode()
    out.write_bytes(data)
    records[target] = dict(source=name,commit=rev,blob=trees[rev][name],original=hashlib.sha256(b).hexdigest(),local=hashlib.sha256(data).hexdigest(),modified=adapt is not None)
def excerpt(name,*ranges):
    lines=read(name).decode().splitlines(keepends=True)
    return ''.join(''.join(lines[a-1:b]) for a,b in ranges)
for name in ('LICENSE','NOTICE','src/crypto.cpp','src/crypto.h','src/launch_session_manager.cpp',
             'src/launch_session_manager.h','src/clipboard_bridge.cpp','src/clipboard_bridge.h',
             'src/streaming/bitrate.cpp','src/streaming/bitrate.h','src/streaming/fec.cpp','src/streaming/fec.h','src/streaming/client_framerate.h','src/rtsp_limits.h'):
    write(name)
for name in ('LICENSE.txt','src/RtspParser.c','src/Rtsp.h','src/Platform.h','src/Limelight.h','src/PyrowaveProtocol.h'):
    write(name,moon)
# MSVC uses a checked string_view iterator even with /O2.
write('src/utility.h',adapt=read('src/utility.h').decode().replace('from_chars(std::begin(number), std::end(number))','from_chars(number.data(), number.data()+number.size())'))
# Minimal data dependencies of launch_session_manager.cpp. No global process or display state.
write('src/rtsp.h',adapt='#pragma once\n#include "crypto.h"\nnamespace rtsp_stream {\n'+
      excerpt('src/rtsp.h',(62,63),(70,71),(85,85),(142,142),(169,169))+'}\n')
write("src/video.h",adapt='#pragma once\n#include <memory>\n#include "streaming/bitrate.h"\nnamespace video {\n'+excerpt("src/video.h",(152,188),(219,219),(224,224),(234,241))+'}\n')
# Extract cmd_announce's SDP parsing and the video request fields. Keep client bitrate
# and transport ceiling separate. No socket replies or downstream encoder selection here.
announce=excerpt('src/rtsp.cpp',(1739,1792),(1807,1822),(1839,1839),(1846,1848),(1851,1851),(1854,1854),
                 (1959,1959),(1990,1999),(2007,2022),(2193,2193),(2196,2203),(2208,2208),
                 (2227,2235),(2255,2255),(2258,2283))
announce=announce.replace('config.audio.channels = getArg','const int channels = getArg').replace('config.audio.channels','channels')
announce=announce.replace('config.audio.flags[audio::config_t::HIGH_QUALITY] = getArg','bool high_quality = getArg').replace('config.audio.flags[audio::config_t::HIGH_QUALITY]','high_quality')
announce=announce.replace('config.controlProtocolType = getArg','const int controlProtocolType = getArg').replace('config.controlProtocolType','controlProtocolType').replace('config.fec_feedback = fec_summary','const bool fec_feedback = fec_summary').replace('config.fec_feedback','fec_feedback')
announce=announce.replace('config.fec_control = std::make_shared','auto fec_control = std::make_shared').replace('config.fec_control','fec_control')
announce=announce.replace('config::stream.fec_auto_max_percentage','auto_max').replace('config::host_max_bitrate_kbps()','ceiling').replace('config.monitor','monitor')
announce=announce.replace('    const bool legacy_rs =','    if (channels < 1 || channels > 12 || monitor.bitrate < 0 || configuredBitrateKbps < 0) return false;\n    maximumBitrateKbps = monitor.bitrate;\n    const bool legacy_rs =')
announce=announce.replace("lines.emplace_back(begin,","lines.emplace_back(std::to_address(begin),")
announce=re.sub(r' +respond\(.*\n +return;', '          return false;',announce)
announce=re.sub(r' +BOOST_LOG.*\n','',announce)
# Reject overlong or non-decimal input before upstream from_view's unchecked arithmetic.
announce=announce.replace('return util::from_view(args.at(key));','''const auto value = args.at(key);
      int checked;
      auto parsed = std::from_chars(value.data(), value.data()+value.size(), checked);
      if (value.empty() || value.size() > 11 || parsed.ec != std::errc{} ||
          parsed.ptr != value.data()+value.size()) throw std::invalid_argument("SDP integer");
      return util::from_view(value);''')
write('src/rtsp.cpp',adapt='''#include "utility.h"
#include "streaming/client_framerate.h"
#include "video.h"
#include "streaming/fec.h"
#include "../moonlight-common-c/src/PyrowaveProtocol.h"
extern "C" {
#include "../moonlight-common-c/src/Rtsp.h"
}
#include <charconv>
#include <unordered_map>
namespace rtsp_stream {
  using namespace std::literals;
  bool announce_video_request(PRTSP_MESSAGE req, video::config_t &monitor, int &configuredBitrateKbps,
                              int &maximumBitrateKbps, unsigned host_fec, bool host_automatic,
                              unsigned auto_max, int ceiling) {
    const std::string_view payload(req->payload, size_t(req->payloadLength));
'''+announce+'''    return true;
  }
}
''')
# Each instance owns its keys and pending session. No credential file, service or
# account store accessed. The verified peer stays local until an owner accepts it.
write('src/nvhttp.h',adapt='''#pragma once
#include "crypto.h"
#include <boost/property_tree/ptree.hpp>
namespace nvhttp {
  namespace pt = boost::property_tree;
'''+excerpt('src/nvhttp.h',(78,90),(92,100),(105,112))+'''
  bool remember_verified(const wchar_t *folder, const std::string &verified_cert);
  int check_persisted(const wchar_t *folder, const std::string &pem, bool revoke);
  struct pairing_context {
    void pairchallenge(pt::ptree &tree);
    crypto::creds_t credentials;
    bool closed = false;
    std::string verified_client_cert;
    void remove_session(pair_session_t &sess) { closed = true; sess = {}; }
    void fail_pair(pair_session_t &, pt::ptree &, const std::string);
    bool getservercert_checked(pair_session_t &, pt::ptree &, const std::string &, const std::string &);
    void getservercert(pair_session_t &, pt::ptree &, const std::string &, const std::string &);
    void clientchallenge(pair_session_t &, pt::ptree &, const std::string &);
    void serverchallengeresp(pair_session_t &, pt::ptree &, const std::string &);
    void clientpairingsecret(pair_session_t &, pt::ptree &, const std::string &);
  };
}
''')
pair=excerpt('src/nvhttp/pairing.cpp',(708,865))+'      verified_client_cert = client.cert;\n'+excerpt('src/nvhttp/pairing.cpp',(874,880))
pair=re.sub(r'(\n  (?:void|bool)\n  |^  void\n  )(\w+)\(',r'\1pairing_context::\2(',pair)
pair=pair.replace('conf_intern.servercert','credentials.x509').replace('conf_intern.pkey','credentials.pkey')
pair+='  void pairing_context::pairchallenge(pt::ptree &tree) {\n'+excerpt('src/nvhttp/pairing.cpp',(460,462))+'  }\n'
# DXGI acquisition from Foundation. Only the calling user's current desktop.
# No UAC changes, hooks, input-desktop switching, capture fallback or readback.
win='src/platform/windows/'
write('src/platform/common.h',adapt='#pragma once\n#include "../../../Foundation/src/platform/common.h"\nnamespace platf {\n'+excerpt('src/platform/common.h',(741,747))+'}\n')
def display(*ranges):
    return excerpt(win+'display.h',*ranges)
def dx(*ranges):
    return excerpt(win+'display_base.cpp',*ranges)
write(win+'display.h',adapt='''#pragma once
#include "../common.h"
#include "../../utility.h"
#include "../../video.h"
#include <d3d11.h>
#include <dxgi1_5.h>
#include <chrono>
namespace platf::dxgi {
''' + display((43,51),(60,60),(63,63),(65,66),(67,69),(71,72),(74,74))+'''
  struct display_base_t {
''' + display((220,226),(237,237)) + '''
    int init(const std::wstring &output_name);
    std::vector<DXGI_FORMAT> get_supported_capture_formats();
  };
''' + display((465,466),(468,469),(472,477),(482,486))+'}\n')
write(win+'display_vram.cpp',adapt='#include "display.h"\nnamespace platf::dxgi {\n'+
      excerpt(win+'display_vram.cpp',(4913,4936)).replace('display_vram_t::','display_base_t::')+'}\n')
d=dx((104,107),(111,129),(131,158),(160,178),(186,195),(197,197),(205,231),(279,311))
d+='''
  int display_base_t::init(const std::wstring &output_name) {
''' + dx((687,692),(705,705)) + '    {\n' + dx((725,727),(735,755)) + '''
          if (desc.AttachedToDesktop) {
''' + dx((762,762),(785,792),(794,808)) + '''
    D3D_FEATURE_LEVEL feature_level {};
''' + dx((815,824),(828,831)).replace('      adapter_p,','      adapter.get(),')+'''
    return 0;
  }
'''
d=d.replace('      for (int x = 0; factory->EnumAdapters1(x, &adapter_p) != DXGI_ERROR_NOT_FOUND; ++x)', '      for (int x = 0; SUCCEEDED(factory->EnumAdapters1(x, &adapter_p)); ++x)')
d=d.replace('output_tmp->GetDesc(&desc);','if (FAILED(output_tmp->GetDesc(&desc))) continue;')
d=d.replace('          // Ensure we can duplicate the current display','          // Stay on the caller\'s desktop.')
write(win+'display_base.cpp',adapt='''#include "display.h"
#include "../../../../Foundation/src/logging.h"
#include <thread>
namespace platf::dxgi {
  using namespace std::chrono_literals;
''' + d + '}\n')
# Client ownership, storage and revocation from pairing.cpp. Instance-scoped so
# different AndroidDesk profiles never share a static authorization store.
write("src/client_session_revocation.h")
write("src/uuid.h",adapt=read("src/uuid.h").decode().replace("uniform_int_distribution<std::uint8_t>", "uniform_int_distribution<unsigned>"))
write("src/client_family.h",adapt='#pragma once\n'+excerpt("src/client_family.h",(18,22),(26,46),(60,67))+'}\n')
write("src/client_family.cpp",adapt='#include "client_family.h"\nnamespace client_family {\n'+excerpt('src/client_family.cpp',(293,330))+'}\n')
def part(*ranges):
    return excerpt('src/nvhttp/pairing.cpp',*ranges)
store = '''
#include "../uuid.h"
#include "../client_family.h"
#include "../client_session_revocation.h"
#include <filesystem>
#include <fstream>
#include <shared_mutex>
#include <boost/property_tree/json_parser.hpp>
#include <windows.h>
namespace nvhttp {
  namespace fs = std::filesystem;
  using namespace std::literals;
  class device_store {
    fs::path state_path;
    std::string unique_id;
''' + part((105,119)) + part((170,170),(172,172),(175,176)).replace('static ','') + '''
  public:
    explicit device_store(const fs::path &folder) : state_path(folder / "AndroidDesk.test.devices.json") {
      load_state();
    }
''' + part((213,216),(218,236)) + '      root.put("root.uniqueid", unique_id);\n' + part((238,295)) + '''
    bool
''' + part((298,328)) + '''
      return save_state();
    }
''' + part((501,503),(505,514),(518,519)) + '''
        throw; // A malformed store must never be overwritten or implicitly trusted.
      }
''' + part((525,532),(534,539),(555,574)) + '''
        if (named_cert.uuid.empty() || !crypto::x509(named_cert.cert)) throw std::invalid_argument("device");
''' + part((575,626),(1132,1157)) + '''
  };
  bool remember_verified(const wchar_t *folder, const std::string &verified_cert) {
    device_store store{folder};
    return store.add_authorized_client("AndroidDesk test",std::string(verified_cert),{});
  }
  int check_persisted(const wchar_t *folder, const std::string &pem, bool revoke) {
    device_store store{folder};
    auto cert = crypto::x509(pem);
    if (!cert) return -1;
    const auto id = store.client_uuid_for_cert(cert.get());
    const auto ref = store.session_authorization(cert.get());
    if (id.empty()) return ref.expired() ? 0 : -2;
    if (ref.expired()) return -3;
    if (revoke && (!store.set_client_enabled(id,false) || !ref.expired())) return -4;
    return 1;
  }
}
'''
store=re.sub(r' +BOOST_LOG.*\n','',store)
store=store.replace('http::unique_id','unique_id').replace('!config::sunshine.flags[config::flag::FRESH_STATE] && ','')
store=store.replace('      bool repair_state_file = false;\n', '').replace('          named_cert_node.put("family"s, client_family::to_string(named_cert.family.family));','          named_cert_node.put("family"s, std::string(client_family::to_string(named_cert.family.family)));')
# Keep the application and any installed software independent: only use the
# caller's new, isolated test directory. Do not take the upstream state path.
write('src/nvhttp/pairing.cpp',adapt='#include "../nvhttp.h"\nnamespace nvhttp {\n'+pair+'}\n'+store)
(base/'sources.json').write_text(json.dumps(records,indent=2)+'\n',encoding='utf8')
print('verified host inputs',len(records))

