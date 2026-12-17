"""Extract the AndroidDesk LAN listener from the pinned Foundation tree (GPL-3.0)."""
from pathlib import Path
import hashlib,json,sys,re
root,tree,dep=map(Path,sys.argv[1:])
out=Path(__file__).resolve().parents[1]/'源码/Native/Listener'
ref=json.loads(tree.read_text())
assert ref['sha']=='92e8a850158e50b8b78e43c8bb9668b1be7b7a36'
blobs={x['path']:x['sha'] for x in ref['tree']}
files={}
def put(path,b,origin,sha,modified):
    dest=out/path
    dest.parent.mkdir(exist_ok=True,parents=True)
    dest.write_bytes(b)
    files[path]=dict(origin=origin,source=sha,local=hashlib.sha256(b).hexdigest(),modified=modified)
def launch_code(lines):
    # WPF owns the allowlist; no executable name or path is accepted over the network.
    return '''  using args_t = web::CaseInsensitiveMultimap;
  static std::atomic_uint32_t session_id_counter{};
'''+lines(131,142)+lines(230,230)+'''  make_launch_session(bool host_audio,const args_t& args) {
'''+lines(232,258)+lines(338,362)+'''
    return launch_session;
  }
'''+lines(413,416)+lines(418,435)+'''    return false;
  }
  void launch(pairing::resp_https_t response,req_https_t request) {
    const auto args=request->parse_query_string();
    constexpr bool idle_resume=false;
'''+lines(892,892)+lines(894,895)+lines(900,903)+'''
    });
'''+lines(687,699)+lines(702,702)+'''
    auto key=get_arg(args,"rikey");
    if(appid!=desk::library.front().id || key.size()!=32 || key.find_first_not_of("0123456789abcdefABCDEF")!=std::string::npos){
      tree.put("root.<xmlattr>.status_code",400);return;
    }
    auto launch_session=make_launch_session(get_arg(args,"localAudioPlayMode")=="1",args);
    if(!launch_session || !launch_session->rtsp_cipher){
      tree.put("root.<xmlattr>.status_code",403);
      tree.put("root.<xmlattr>.status_message","Encrypted RTSP required");return;
    }
    launch_session->client_cert_uuid=request->client_uuid;
    launch_session->rtsp_peer_address=request->remote_endpoint().address().to_string();
    if(!register_launch_ticket(tree,launch_session,result_node))return;
    desk::observe({{"step","launch"},{"width",launch_session->width},{"height",launch_session->height},{"fps",launch_session->fps}});
'''+lines(845,849).replace('net::addr_to_url_escaped_string(request->local_endpoint().address())','request->local_endpoint().address().to_string()').replace('net::map_port(', 'desk::port + (')+'  }\n'
for path in ('src/'+x for x in '''platform/windows/publish.cpp thread_safe.h rtsp.h rtsp.cpp rtsp_limits.h launch_session_manager.h launch_session_manager.cpp streaming/expected_failures.h stream.h globals.h client_family.cpp client_family.h client_session_revocation.h crypto.cpp crypto.h utility.h uuid.h nvhttp.h
http/server.h http/server.cpp http/types.h http/types.cpp http/headers.h http/ostream.h nvhttp/pairing.h nvhttp/pairing.cpp
nvhttp/pairing_pending.h nvhttp/pairing_pending.cpp nvhttp/apps.cpp nvhttp.cpp'''.split()):
    b=(root/path).read_bytes()
    sha=hashlib.sha1(b'blob %d\0'%len(b)+b).hexdigest()
    assert sha==blobs[path],path
    x=b.decode()
    def lines(a,z):return ''.join(b.decode().splitlines(True)[a-1:z])
    def cut(a,z,repl=''):
        global x
        x=x[:x.index(a)]+repl+x[x.index(z,x.index(a)):]
    if path=='src/utility.h':
        x=x.replace('from_chars(std::begin(number), std::end(number))','from_chars(number.data(),number.data()+number.size())')
    if path=='src/uuid.h':
        x=x.replace('uniform_int_distribution<std::uint8_t>','uniform_int_distribution<unsigned>')
    if path=='src/thread_safe.h':
        x=lines(1,419)+'}\n'
    if path=='src/platform/windows/publish.cpp':
        x=lines(1,12)+'''#include "DeskBinding.h"
#include "src/thread_safe.h"
using namespace std::literals;
namespace desk {
constexpr auto SERVICE_TYPE_DOMAIN = L"_androiddesk._tcp.local"sv;
'''+lines(95,188).replace('platf::get_host_name()', 'std::wstring(desk::name.begin(),desk::name.end())').replace("from_utf8(net::mdns_instance_name(hostname) + '.')", "hostname + L'.'").replace('from_utf8(hostname + ".local")','hostname + L".local"').replace('net::map_port(nvhttp::PORT_HTTP)','desk::port').replace('_DnsService','DnsService').replace('alarm->wait();','if(!alarm->wait_for(3s)) return -1;')+'''
  bool publish(bool enable) {
    static PDNS_SERVICE_INSTANCE active{};
    if(!enable&&!active)return true;
    return service(enable,active)==0;
  }
}
'''
        x=re.sub(r'print_status\(.*?;','',x)
    if path=='src/http/server.cpp':
        x=x.replace('use_certificate_chain_file(impl->certificate)','use_certificate_chain(net::buffer(impl->certificate))').replace('use_private_key_file(impl->key,','use_private_key(net::buffer(impl->key),')
        anchor='        if (impl->verify) {'
        assert x.count(anchor)==1
        x=x.replace(anchor,anchor+"""
          // Scope mutual TLS resumption to this in-process AndroidDesk service.
          static const unsigned char scope[]="AndroidDesk.LanHost.v1";
          if(SSL_CTX_set_session_id_context(impl->tls.native_handle(),scope,sizeof(scope)-1)!=1)
            throw std::runtime_error("TLS session identity unavailable");""")
    if path=='src/nvhttp.h':
        x=x.replace('#include "thread_safe.h"','namespace safe { template<class> class queue_t; }')
    if path.endswith('pairing.cpp'):
        cut('#include "src/config.h"', '#include "src/utility.h"', '#include "DeskBinding.h"\n')
        cut('          if (config::sunshine.flags[config::flag::PIN_STDIN]', '              if (!pairing_pending::can_add', '          {\n            {\n')
        x=x.replace('file_handler::path_from_utf8(config::nvhttp.file_state)','desk::state_file')
        x=x.replace('config::nvhttp.file_state','"AndroidDesk"').replace('config::nvhttp.pair_max_attempts','10')
        x=x.replace('!config::sunshine.flags[config::flag::FRESH_STATE]', 'true').replace('config::sunshine.flags[config::flag::FRESH_STATE]', 'false')
        x=x.replace('if (repair_state_file) save_state(false);','if (repair_state_file || fs::exists(state_path) || !save_state(false)) throw std::runtime_error("Device state unavailable");')
        x=x.replace('  void\n  remove_session(const pair_session_t &sess) {','  void reset_requests() {\n    std::lock_guard lock(map_id_sess_mutex);\n    while (!map_id_sess.empty()) remove_session(map_id_sess.begin()->second);\n  }\n  void\n  remove_session(const pair_session_t &sess) {')
    if path.endswith('pairing_pending.cpp'):
        cut('#include "src/globals.h"','#include "src/uuid.h"','#include "DeskBinding.h"\n')
        cut('      const auto *newest', '    void\n    erase_locked','    }\n\n') if '      const auto *newest' in x else cut('      entry_t *newest', '    void\n    erase_locked','    }\n\n')
        # Snapshot() purges expired entries. The WPF dispatcher requests a snapshot every tick.
        cut('    task_pool.pushDelayed','    return add_result_e::added;')
    if path=='src/globals.h':
        x='#pragma once\n'+re.search(r'#define SS_ENC_MIC .*',x)[0]+'\n'
        common=root/'third-party/moonlight-common-c/src/Limelight-internal.h'
        assert hashlib.sha256(common.read_bytes()).hexdigest()=='54cedf8ad839825d4fd17813858ebba714e3bf64546d18006372854b7394afcb'
        x+='\n'+'\n'.join(line for line in common.read_text().splitlines() if line.startswith('#define SS_ENC_'))+'\n'
        caps=common.with_name('Limelight.h')
        assert hashlib.sha256(caps.read_bytes()).hexdigest()=='026645bd6415a943c0420b3628bd954013ba701c903bacfc880ee5e307384720'
        x+='\n'.join(line for line in caps.read_text().splitlines() if re.match(r'#define SCM_(H264|HEVC|AV1_MAIN8) ',line))+'\n'
    if path=='src/stream.h':continue
    if path=='src/rtsp.h':
        x='''#pragma once
#include "launch_session_manager.h"
#include <optional>
namespace rtsp_stream {
'''+lines(39,39)+lines(62,71)+lines(84,97)+lines(114,115)+lines(142,144)+lines(147,150)+'''
    bool stream_session_started{};
    std::string stream_announce_payload;
  };
  bool listen(const std::string&);
  void shutdown();
  launch_ticket_register_e launch_session_raise(std::shared_ptr<launch_session_t>);
}
'''
    if path=='src/rtsp.cpp':
        # Preserve socket framing, claim/decrypt, replay handling and traffic budgets.
        # A successful ANNOUNCE owns the media sockets. PLAY gates capture.
        x='''#include "DeskBinding.h"
#include "rtsp.h"
#include "stream.h"
#include "globals.h"
#include "rtsp_limits.h"
#include "streaming/expected_failures.h"
#include "video.h"
#include <boost/asio.hpp>
#include <boost/bind/bind.hpp>
#include <boost/algorithm/string.hpp>
#include <thread>
extern "C" {
#include "moonlight-common-c/src/Rtsp.h"
}
'''+lines(66,73)+'''
  constexpr auto timeout=10s;
  bool announce_video_request(PRTSP_MESSAGE, video::config_t &, int &, int &, unsigned, bool, unsigned, int,int&,int&,stream::config_t&);
'''+lines(248,293)+lines(296,742)+lines(746,773)+lines(777,845)+'''
        io_context.stop();
'''+lines(847,903)+lines(915,934)+lines(936,944)+'''
    void iterate() {io_context.run();}
    void stop(){io_context.stop();}
'''+lines(1121,1123)+lines(1125,1131)+lines(1191,1222)+lines(1228,1302)+lines(1312,1322)+lines(1371,1372)+lines(1378,1378)+lines(1383,1383)+lines(1414,1415)+lines(1419,1419)+'    if(desk::codec_mask & SCM_HEVC)\n'+lines(1434,1434)+'    if(desk::codec_mask & SCM_AV1_MAIN8)\n'+lines(1438,1438)+lines(1528,1564)+lines(1571,1572)+lines(1575,1609)+lines(1699,1712)+lines(2394,2397)+'''
    if(session.stream_session_started){
      int code=desk::started(session.id) && payload==session.stream_announce_payload?200:455;
      respond(sock,session,&option,code,code==200?"OK":"Invalid State",req->sequenceNumber,{});return;
    }
    stream::config_t config{};
    auto& monitor=config.monitor;
    config.audio.continuous=session.continuous_audio;
    int configured=0,maximum=0;
    desk::ShardCheck stats{};
    try { if(payload.empty() || !announce_video_request(req.get(),monitor,configured,maximum,20,false,20,0,stats.packetSize,stats.minimum,config))throw std::invalid_argument("sdp"); }catch(...){
      respond(sock,session,&option,400,"Bad Request",req->sequenceNumber,{});
      return;
    }
    config.packetsize=stats.packetSize;
    config.minRequiredFecPackets=stats.minimum;
    if(!config.fec_control||config.packetsize<256||config.packetsize>65000||stats.minimum<0||stats.minimum>255||
       (config.audio.channels!=2&&config.audio.channels!=6&&config.audio.channels!=8&&config.audio.channels!=12)||
       (config.audio.packetDuration!=5&&config.audio.packetDuration!=10)){
      respond(sock,session,&option,415,"Unsupported format",req->sequenceNumber,{});server->session_clear(session.id);return;
    }
    stats.fec=monitor.bitrate_budget->applied().fec_percentage;
    int sdk=desk::configure(monitor,&stats);
    desk::observe({{"step","ANNOUNCE"},{"width",monitor.width},{"height",monitor.height},{"fps",monitor.framerate},
      {"kbps",configured},{"maximum",maximum},{"budget",monitor.bitrate},{"format",monitor.videoFormat},
      {"fec",monitor.bitrate_budget->applied().fec_percentage},{"sdk",sdk},{"frameBytes",stats.frameBytes},{"packetSize",stats.packetSize},{"dataCount",stats.data},{"parityCount",stats.parity},{"recovered",stats.recovered},{"encrypted",session.rtsp_cipher.has_value()}});
    int code=sdk<0?415:desk::begin(session,config,sock.remote_endpoint().address().to_string(),sock.local_endpoint().address().to_string());
    if(code!=200){
      respond(sock,session,&option,code,code==403?"Desktop permission required":"Media setup failed",req->sequenceNumber,{});
      server->session_clear(session.id);return;
    }
'''+lines(2402,2402)+lines(2415,2415)+lines(2417,2417)+lines(2439,2451)+'''
    if(!session.stream_session_started || !desk::play(session.id)){
      respond(sock,session,&option,455,"Invalid State",req->sequenceNumber,{});return;
    }
'''+lines(2452,2453)+'''
  static std::unique_ptr<rtsp_server_t> active;
  static std::thread worker;
  launch_ticket_register_e launch_session_raise(std::shared_ptr<launch_session_t> launch_session) {
    return active->session_raise(std::move(launch_session));
  }
  bool listen(const std::string& address) {
    active=std::make_unique<rtsp_server_t>();
    auto &server=*active;
'''+lines(2459,2463)+'''
    boost::system::error_code ec;
    if(server.bind(address,desk::port+RTSP_SETUP_PORT,ec)){active.reset();return false;}
    worker=std::thread([]{
      try {active->iterate();} catch(...) {desk::observe({{"step","RTSP_ERROR"}});}
    });
    return true;
  }
  void shutdown(){
    if(active)active->stop();
    if(worker.joinable())worker.join();
    desk::end_stream();active.reset();
  }
}
'''
        x=x.replace('std::end(socket->msg_buf)','(socket->msg_buf.data()+socket->msg_buf.size())').replace('std::end(msg_buf)','(msg_buf.data()+msg_buf.size())')
        x=x.replace('net::af_e af','const std::string& bind_addr_str').replace('net::bind_uses_ipv4(af) ? tcp::v4() : tcp::v6()', 'tcp::v4()').replace('config::stream.ping_timeout','timeout')
        x=x.replace('net::addr_to_normalized_string(remote_endpoint.address())','remote_endpoint.address().to_string()')
        x=x.replace('net::map_port(', 'desk::port + (').replace('print_msg(req.get());','')
        x=x.replace('std::string_view type { begin,','std::string_view type { std::to_address(begin),')
        x=x.replace('util::from_chars(begin, std::end(content))','util::from_chars(std::to_address(begin),content.data()+content.size())')
        x=x.replace('auto begin = std::find(std::begin(target)', '''if(target.find('=')==std::string_view::npos)return cmd_not_found(sock,session,std::move(req));
    auto begin = std::find(std::begin(target)''')
        x=x.replace('if (_launch_sessions.release','if (!stopping && _launch_sessions.release').replace('void stop(){io_context.stop();}', 'std::atomic_bool stopping{false};\n    void stop(){stopping=true;io_context.stop();}')
    if path=='src/nvhttp.cpp':
        x='''#include "DeskBinding.h"
#include "src/nvhttp/pairing.h"
#include "rtsp.h"
#include <boost/property_tree/xml_parser.hpp>
namespace nvhttp {
  using namespace std::literals;
  namespace pt = boost::property_tree;
'''
        x+=launch_code(lines)
        x+='''\n'''+lines(552,554)+lines(581,599).replace("config::nvhttp.sunshine_name","desk::name")+lines(601,603).replace('net::map_port(', 'desk::port + (')+'''
    tree.put("root.mac", "00:00:00:00:00:00");
    tree.put("root.LocalIP", local_endpoint.address().to_string());
    const uint32_t codec_mode_flags = desk::codec_mask;
'''+lines(659,663).replace('proc::proc.running()', '0')+lines(676,680)+'''
  void routes(web::Server<web::HTTP>& http_server, web::Server<SunshineHTTPS>& https_server) {
    https_server.resource["^/launch$"]["GET"] = launch;
    constexpr bool close_verify_safe=false;
'''+lines(1343,1345)+lines(1348,1349)+lines(1457,1458)+'''
    https_server.resource["^/applist$"]["GET"] = desk::list;
    // Recheck a cached TLS identity after revocation, including on keep-alive.
    for (auto &[path,methods] : https_server.resource) {
      auto &get=methods.at("GET");
      get=[handler=get](auto response,auto request) {
        if (!is_client_enabled(request->client_uuid))
          return pairing::reject_https_peer(response,request,web::PeerVerification::denied);
        handler(response,request);
      };
    }
  }
}
'''
    if path.endswith('apps.cpp'):
        x='''#include "DeskBinding.h"
#include <boost/property_tree/xml_parser.hpp>
namespace desk {
  namespace pt = boost::property_tree;
  using namespace std::literals;
  void list(nvhttp::pairing::resp_https_t response, nvhttp::pairing::req_https_t request) {
'''+lines(138,150)+'''
    for (const auto &proc : library) {
'''+lines(153,157).replace('video::active_hevc_mode == 3 ? 1 : 0','0').replace('default_apps::client_name(proc.default_id, proc.name)','proc.name')+lines(187,189)+'}\n'
    if x.encode()!=b:x='// SPDX-License-Identifier: GPL-3.0-only\n// AndroidDesk LAN integration. Adaptations recorded in tools/import_listener.py.\n'+x
    put('src/rtsp_listener.cpp' if path=='src/rtsp.cpp' else path,x.encode(),path,sha,x.encode()!=b)
for p,rel in [('single_include/nlohmann/json.hpp','nlohmann/json.hpp'),('LICENSE.MIT','nlohmann/LICENSE.MIT')]:
    b=(dep/p).read_bytes()
    put(rel,b,'nlohmann/json/'+p,hashlib.sha256(b).hexdigest(),False)
from import_shards import extract as extract_shards
extract_shards(root,blobs,put)
from import_media import extract as extract_media
extract_media(root,blobs,put)
from import_conversion import extract
extract(root,blobs,put)
(out/'sources.json').write_text(json.dumps(files,indent=2)+'\n')
