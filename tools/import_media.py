"""Extract the in-process Foundation session, Windows transport and capture modules.
SPDX-License-Identifier: GPL-3.0-only. Line numbers refer to Foundation 92e8a850.
"""
import json, hashlib, re
from pathlib import Path

def extract(root,blobs,put):
    note='// SPDX-License-Identifier: GPL-3.0-only\n// Foundation 92e8a850. AndroidDesk bindings in tools/import_media.py\n'
    def source(path):
        raw=(root/path).read_bytes()
        assert hashlib.sha1(b'blob %d\0'%len(raw)+raw).hexdigest()==blobs[path],path
        a=raw.decode().splitlines(True)
        def take(*pairs):
            return ''.join(''.join(a[i-1:j]) for i,j in zip(pairs[::2],pairs[1::2]))
        return take
    def save(name,x,*src):
        put('src/'+name,(note+x).encode(),src,[blobs.get(k,lock.get(k)) for k in src],True)
    lock=json.loads(Path(__file__).with_name('media.lock.json').read_bytes())
    common='third-party/moonlight-common-c/'
    assert blobs[common[:-1]]=='0bebe7a182f68e9d1722136d5144c14afc46702e'
    for p,h in lock.items():
        b=(root/p).read_bytes()
        assert hashlib.sha256(b).hexdigest()==h,p
        if p.startswith(common+'enet/'): put(p[len(common):],b,p,h,False)
    def ml(name,i,j):
        p=common+'src/'+name
        assert p in lock
        return ''.join((root/p).read_bytes().decode().splitlines(True)[i-1:j])
    for name in ['platform/datagram_send.h','streaming/broadcast_send.h','streaming/video_pacing.h','streaming/measured_bitrate.h']:
        p='src/'+name
        source(p)
        put(p,(root/p).read_bytes(),p,blobs[p],False)
    s=source('src/stream.cpp')
    h=source('src/stream.h')
    net=source('src/network.cpp')
    v=source('src/video.cpp')
    misc=source('src/platform/windows/misc.cpp')
    a=source('src/audio.cpp')
    ah=source('src/audio.h')
    w=source('src/platform/windows/audio.cpp')
    pl=source('src/platform/common.h')
    # i/o port ownership is per listener, with exclusive binding to the selected IPv4 interface.
    x='''#pragma once
#include "video.h"
#include "streaming/fec.h"
#include <mutex>
#include <optional>
#include <atomic>
namespace audio {
  struct config_t { int channels{},packetDuration{}; bool high_quality{},continuous{}; };
}
namespace stream {
'''+h(33,36,58,80,82,151)+'''}
namespace desk {
  bool permit(const std::string&,bool);
  void end_stream();
  void poll_media(nlohmann::json&);
  bool play(uint32_t);
  bool started(uint32_t);
  int begin(rtsp_stream::launch_session_t&,stream::config_t&,const std::string&,const std::string&);
}
'''
    save('stream.h',x,'src/stream.h')
    x='''#include <boost/asio.hpp>
#include <mstcpip.h>
#include <mswsock.h>
#include "platform/datagram_send.h"
namespace platf {
'''+misc(2085,2110,2229,2245,2247,2301,2307,2337,2339,2368,2372,2380,2382,2383)+'}\n'
    save('datagram_win.cpp',x,'src/platform/windows/misc.cpp')
    # Default render endpoint only. Keep Windows device policy and volume untouched.
    x='''#include "src/thread_safe.h"
#include "DeskCapture.h"
#include <windows.h>
#include <audioclient.h>
#include <mmdeviceapi.h>
#include <avrt.h>
#include <ks.h>
#include <ksmedia.h>
#include <opus_multistream.h>
#include <optional>
#include <thread>
namespace platf {
'''+pl(280,334,741,747)+'''
  template<class T> void Release(T* obj){obj->Release();}
}
'''+w(47,49,52,196,236,255,300,386,389,410,517,875)+'''
}
namespace audio {
'''+ah(35,54,126,127)+a(36,36,288,357,828,848)+'''
  using sample_queue_t=std::shared_ptr<safe::queue_t<std::vector<float>>>;
  struct config_t {int packetDuration;};
  static void encodeOpusThread(sample_queue_t samples, const opus_stream_config_t &stream,
      const config_t &config, desk::Sound& output) {
'''+a(402,409)+'''
    if(!opus){samples->stop();return;}
'''+a(411,424,430,435)+'''
        samples->stop();return;
      }
'''+a(441,441)+'''
      output.submit(packet.begin(),bytes);
    }
  }
}
namespace desk {
void capture_audio(Sound& output,int channels,bool high,int packetDuration,bool continuous) {
    using namespace audio;
    if(FAILED(CoInitializeEx(nullptr,COINIT_MULTITHREADED)))return;
    auto com=util::fail_guard([]{CoUninitialize();});
    const auto& stream=stream_configs[map_stream(channels,high)];
    const config_t config{packetDuration};
    int capture_channels=channels;
    auto shutdown_event=output.shutdown;
'''+a(697,697)+'''
    auto mic=std::make_unique<platf::audio::mic_wasapi_t>();
    if(mic->init(stream.sampleRate,frame_size,channels,continuous,{}))return;
'''+a(687,687)+'''
    std::thread thread([&]{try{encodeOpusThread(samples,stream,config,output);}catch(...){samples->stop();}});
'''+a(690,693,695,695,699,699,718,728)+'''
        if (mic=std::make_unique<platf::audio::mic_wasapi_t>();mic->init(stream.sampleRate,frame_size,channels,continuous,{}))return;
        continue;
'''+a(736,738)+'''
      if(!samples->running())return;
      if(std::any_of(sample_buffer.begin(),sample_buffer.end(),[](float f){return std::abs(f)>0.0003f;}))output.signal();
'''+a(749,750)+'''
}
}
'''
    x=x.replace('class mic_wasapi_t: public mic_t','class mic_wasapi_t').replace(' override','').replace('default_device(device_enum)','default_device_quiet(device_enum)').replace('constexpr WAVEFORMATEXTENSIBLE','inline WAVEFORMATEXTENSIBLE')
    x=re.sub(r'BOOST_LOG\(.*?;', '',x,flags=re.S)
    x=re.sub(r'\b(?:CLSID|IID)_(MMDeviceEnumerator|IMMDeviceEnumerator|IAudioClient|IAudioCaptureClient)\b',r'__uuidof(\1)',x)
    save('sound_win.cpp',x,'src/platform/windows/audio.cpp','src/audio.cpp','src/audio.h','src/platform/common.h')
    save('frame_loop.inl',v(4607,4607)+'''
    bool requested_idr_frame=true;
    while(output.running()) {
'''+v(3934,3937).replace("idr_events->peek()","output.idr()").replace("idr_events->pop()","output.take()")+'''
      if(!acquire(requested_idr_frame))return;
      if(!available)continue;
      auto frame_index=frame_nr++;
      bool force_idr=requested_idr_frame;
'''+v(1094,1095).replace('device->nvenc->','encoder->')+'''
      if(result.data.empty())return;
      requested_idr_frame=false;
      output.submit(frame_index,result.idr,result.data.data(),result.data.size(),timestamp);
    }
''','src/video.cpp')
    # Keep broadcast queues per session. Direct references cannot resolve to another peer on reconnect.
    x='''#include <boost/asio.hpp>
#include <boost/endian/arithmetic.hpp>
#include "DeskBinding.h"
#include "src/thread_safe.h"
#include "DeskCapture.h"
#include "src/rtsp.h"
#include "src/stream.h"
#include "src/globals.h"
#include "src/streaming/broadcast_send.h"
#include "src/streaming/video_pacing.h"
#include "src/streaming/measured_bitrate.h"
#include "nanors/rs.h"
#include <enet/enet.h>
#include <thread>
namespace platf {bool send(send_info_t&);bool send_batch(batched_send_info_t&);}
namespace net {
'''+net(306,317)+'''
  using peer_t=ENetPeer*;
  using packet_t=util::safe_ptr<ENetPacket,enet_packet_destroy>;
  using host_t=util::safe_ptr<ENetHost,free_host>;
  host_t host_create(const std::string& bind_addr, ENetAddress &addr,uint16_t port){
'''+net(288,292,294,304).replace('bind_uses_ipv4(af) ? AF_INET : AF_INET6','AF_INET').replace('enet_address_set_host(&addr, bind_addr.c_str());','if(enet_address_set_host(&addr, bind_addr.c_str())!=0)return {};')+'''
}
namespace audio {using buffer_t=util::buffer_t<uint8_t>;}
'''+ml('Limelight-internal.h',117,117)+s(114,191,225,230,244,245)+ml('Video.h',20,48)+ml('RtpAudioQueue.h',11,24)+s(246,313,402,419,434,439,460,475,484,500,1281,1386,1395,1433)+'''
  constexpr auto ping_limit=10s;
  struct packet_t {
    uint64_t index;
    bool idr;
    std::vector<uint8_t> bytes;
    std::optional<std::chrono::steady_clock::time_point> frame_timestamp;
    unsigned fec_percentage;
    bool is_idr()const{return idr;}
    uint64_t frame_index()const{return index;}
    bool after_ref_frame_invalidation=false;
    auto data() const{return bytes.data();}
    auto data_size() const{return bytes.size();}
  };
'''+s(644,646,651,658,662,662,668,668,676,683,689,689,691,695)+'''
      std::shared_ptr<safe::event_t<bool>> idr_events = std::make_shared<safe::event_t<bool>>();
'''+s(702,717,725,737)+'''
    } control{};
    uint32_t launch_session_id{};
    std::shared_ptr<safe::event_t<bool>> shutdown_event=std::make_shared<safe::event_t<bool>>();
    std::atomic_bool playing{},authenticated{};
    std::atomic_int fault{};
    std::atomic_uint64_t frames{},encoded{},sent{},sounds{},signal{},inputs{},dropped{},pings{};
    streaming::measured_bitrate_window_t measured_bitrate;
    asio::io_context io;
    udp::socket picture{io},sound{io};
    std::thread controlThread,sendVideo,sendAudio;
    std::shared_ptr<safe::queue_t<packet_t>> images=std::make_shared<safe::queue_t<packet_t>>(12);
    std::shared_ptr<safe::queue_t<audio::buffer_t>> samples=std::make_shared<safe::queue_t<audio::buffer_t>>(64);
    bool running()const{return lifecycle.state()==session::state_e::RUNNING;}
  };
  namespace session {
    void
'''+s(4922,4926,4936,4936)+'''
      session.images->stop();
      session.samples->stop();
    }
  }
'''+s(919,969,502,503)+'''
    session_t* current{};
    net::host_t _host;
'''+s(540,555,567,570,573,573)+'''
    session_t* get_session(net::peer_t peer,uint32_t connect_data) {
      auto session_p=current;
      if(session_p->control.peer)return session_p->control.peer==peer?session_p:nullptr;
      if(peer->address.address.ss_family!=AF_INET ||
          reinterpret_cast<sockaddr_in*>(&peer->address.address)->sin_addr.s_addr!=htonl(asio::ip::make_address_v4(session_p->control.expected_peer_address).to_uint()))return nullptr;
'''+s(1173,1180,1193,1193,1207,1207)+'''
    }
'''+s(1220,1229,1235,1248,1250,1255,1258,1261)+'''
        if(packet->dataLength<2)return;
'''+s(1262,1279)+'''
  };
  void controlBroadcastThread(control_server_t* server) {
'''+s(2127,2137,2155,2157,2159,2160)+'''
    server->map(packetTypes[IDX_INVALIDATE_REF_FRAMES],[](session_t* session,const std::string_view&){
      session->video.idr_events->raise(true);
    });
'''+s(2574,2576)+'''
      if(payload.size()<sizeof(control_encrypted_t)-2)return;
'''+s(2577,2581)+'''
      if(size_t(length)+2!=payload.size())return;
'''+s(2582,2622)+'''
      if(plaintext.size()<4)return;
      session->authenticated=true;
'''+s(2623,2634)+'''
        if(session->playing && session->running() && desk::dispatch(plaintext))++session->inputs;
'''+s(2636,2640)+'''
    auto session=server->current;
    while_starting_do_nothing(session->lifecycle);
    auto reset=util::fail_guard([]{desk::release_input();});
    while(session->running()){
      server->iterate(8ms);
      auto now=std::chrono::steady_clock::now();
'''+s(2669,2669,2672,2673)+'''
    }
'''+s(2883,2892,2908,2909)+'''
      if(!payload.empty() && !server->send(payload,session->control.peer)){
        server->flush();
        // Let the reliable termination reach V+ before the per-session host is destroyed.
        enet_peer_disconnect_later(session->control.peer,0);
        auto deadline=std::chrono::steady_clock::now()+300ms;
        ENetEvent e{};
        while(std::chrono::steady_clock::now()<deadline){
          if(enet_host_service(server->_host.get(),&e,10)<=0)continue;
          if(e.type==ENET_EVENT_TYPE_RECEIVE)enet_packet_destroy(e.packet);
          if(e.type==ENET_EVENT_TYPE_DISCONNECT && e.peer==session->control.peer)break;
        }
      }
    }
'''+s(2921,2922,3752,3759)+'''
  void videoBroadcastThread(session_t* session){
    auto& sock=session->picture;
    auto packets=session->images;
'''+s(3765,3765,3776,3776,3784,3784)+'''
    while(auto packet=packets->pop()){
      if(!session->running())break;
      auto lowseq=session->video.lowseq;
'''+s(3855,3856)+'''
      const auto& source_address=session->localAddress;
'''+s(3859,3859)+'''
      const auto encoded_bytes=payload.size();
      const bool is_pyrowave=false,prefix=false;
      const size_t already_sent=0;
      unsigned requested_fec=0,fecPercentage=0;
'''+s(3886,3897,3958,3960,3973,3974,3977,4009,4015,4022)+'''
      auto frame_interval=streaming::video_frame_interval(session->config.monitor.get_effective_framerate());
'''+s(4027,4038)+'''
      auto presentation_time=packet->frame_timestamp.value_or(pacing.start);
      bool direct_usb_frame_failed=false;
'''+s(4046,4048,4050,4074,4078,4079,4082,4146,4152,4155,4157,4158,4186,4186,4192,4195)+'''
      session->dropped+=dropped_packets;
'''+s(4197,4199,4207,4207,4210,4216,4226,4229)+'''
      if(frame_sent_packets)++session->sent;
    }
  }
  void audioBroadcastThread(session_t *session) {
    auto& sock=session->sound;
    auto packets=session->samples;
'''+s(4266,4268)+'''
    if(!rs)throw std::runtime_error("audio RS");
'''+s(4275,4280,4287,4287)+'''
      if(!session->running())break;
      auto& packet_data=*packet;
'''+s(4325,4326)+'''
      const auto& source_address=session->localAddress;
'''+s(4329,4334)+'''
      bool audio_encryption_enabled = (session->config.encryptionFlagsEnabled & SS_ENC_AUDIO)!=0;
'''+s(4357,4358,4375,4376)+'''
        throw std::runtime_error("audio cipher");
      }
'''+s(4382,4386,4389,4394)+'''
          [&]{++session->dropped;},[]{});
      };
'''+s(4400,4440)+'''
    }
  }
'''
    x=x.replace('if (next + slice_size > end)','if (slice_size > static_cast<size_t>(end-next))')
    x=x.replace('std::begin(payload)','payload.data()').replace('std::end(payload)','(payload.data()+payload.size())')
    x=x.replace('reed_solomon_encode(rs.get(), shards_p.begin(), nr_shards, blocksize);','if(!rs || reed_solomon_encode(rs.get(), shards_p.begin(), int(nr_shards), int(blocksize)))throw std::runtime_error("RS");')
    x=x.replace('session->video.cipher->encrypt(', 'if(session->video.cipher->encrypt(').replace('prefix->tag, (uint8_t *) inspect, &iv);','prefix->tag, (uint8_t *) inspect, &iv)<0)throw std::runtime_error("video cipher");')
    x=x.replace('timer->sleep_for','std::this_thread::sleep_for').replace('config::video.video_pacing_threshold','64*1024')
    x=x.replace('platf::send, submitted','platf::send').replace('session.get(),','session,').replace('config::stream.ping_timeout','ping_limit')
    x=x.replace('control_server_t::','').replace('!= connect_data) {\n            continue;', '!= connect_data) {\n            return nullptr;')
    x=x.replace('if (enet_peer_send','if(!packet)return -1;\n      if (enet_peer_send')
    x=x.replace('<<std::endl','<<std::endl').replace('namespace asio =','namespace asio =')
    x=x.replace('std::uint64_t lowseq;','std::uint64_t lowseq{};')
    x=x.replace('        case ENET_EVENT_TYPE_DISCONNECT:', '        case ENET_EVENT_TYPE_DISCONNECT:\n          session->control.peer=nullptr;')
    x=x.replace('!= connect_data) {\n          continue;', '!= connect_data) {\n          return nullptr;')
    x+='''
  // One queue owner per socket. Feed the original ping validation directly from this socket.
  int recv_ping(session_t* session,udp::socket& sock,std::string_view expected_payload,udp::endpoint& peer){
    bool validated=false;
'''+s(4635,4638).replace('config::stream.ping_timeout','ping_limit').replace('while (','while (session->running() && ')+'''
      current_time=std::chrono::steady_clock::now();
      if(!session->playing||!session->authenticated){std::this_thread::sleep_for(2ms);continue;}
      udp::endpoint recv_peer;
      std::array<char,2048> data{};
      sys::error_code ec;
      auto n=sock.receive_from(asio::buffer(data),recv_peer,0,ec);
      if(ec){std::this_thread::sleep_for(2ms);continue;}
      if(recv_peer.address()!=peer.address())continue;
      std::string msg(data.data(),n);
      ++session->pings;
      if(msg.find(expected_payload)==std::string::npos)continue;
'''+s(4667,4670,4677,4678,4680,4681)+'''
    auto global_shutdown_event=session->shutdown_event;
'''+s(4683,4688)+'''
    if(recv_ping(session,session->picture,session->video.ping_payload,session->video.peer))return;
    desk::Picture output{
      [=]{return session->running();},
      [=](int n,bool idr,const uint8_t* bytes,size_t size,auto at){
        auto& budget=*session->config.monitor.bitrate_budget;
        session->images->raise(packet_t{uint64_t(n),idr,{bytes,bytes+size},at,budget.applied().fec_percentage});
        ++session->frames;session->encoded+=size;
      },[=]{return session->video.idr_events->peek();},[=]{session->video.idr_events->pop();}
    };
    desk::capture_video(session->config.monitor,output);
  }
'''+s(4733,4734)+'''
    auto global_shutdown_event=session->shutdown_event;
'''+s(4736,4741)+'''
    if(recv_ping(session,session->sound,session->audio.ping_payload,session->audio.peer))return;
    desk::Sound output{
      [=](const uint8_t* bytes,int len){
        audio::buffer_t data(size_t(len),bytes);
        session->samples->raise(std::move(data));++session->sounds;
      },[=]{++session->signal;},session->shutdown_event.get()
    };
    auto& ac=session->config.audio;
    desk::capture_audio(output,ac.channels,ac.high_quality,ac.packetDuration,ac.continuous);
  }
  namespace session {
'''+s(5413,5415,5420,5420,5425,5425,5429,5429,5448,5448,5457,5457,5464,5467,5472,5473,5477,5483,5490,5521,5527,5527,5531,5532)+'''
    void join(session_t& session){
      if(session.videoThread.joinable())
'''+s(5054,5054)+'''
      if(session.audioThread.joinable())
'''+s(5057,5057)+'''
      if(session.controlThread.joinable())session.controlThread.join();
      if(session.sendVideo.joinable())session.sendVideo.join();
      if(session.sendAudio.joinable())session.sendAudio.join();
      session.lifecycle.set_state(state_e::STOPPED);
    }
    int start(session_t &session,const std::string& addr_string,const std::string& bind_addr_str) {
'''+s(5247,5248,5252,5255,5259,5259).replace('config::stream.ping_timeout','ping_limit')+'''
      auto server=std::make_shared<control_server_t>();
      server->current=&session;
      auto protocol=udp::v4();
'''+s(4458,4460).replace('net::map_port(', 'desk::port + (')+'''
      ENetAddress address{};
      server->_host=net::host_create(bind_addr_str,address,control_port);
      if(!server->_host)return -1;
'''+s(4468,4482,4485,4510,4515,4520,4522,4523).replace('ctx.video_sock','session.picture').replace('ctx.audio_sock','session.sound').replace('native_non_blocking','non_blocking')+'''
      session.localAddress=bind_addr;
      auto worker=[&session](auto action,int fault){
        return std::thread([&session,action,fault]{
          while_starting_do_nothing(session.lifecycle);
          try{action();}catch(...){session.fault=fault;stop(session,stop_reason_e::protocol_error);}
        });
      };
'''+s(5260,5263)+'''
      session.controlThread=worker([server]{controlBroadcastThread(server.get());},1);
      session.sendAudio=worker([&session]{audioBroadcastThread(&session);},2);
      session.sendVideo=worker([&session]{videoBroadcastThread(&session);},3);
      session.audioThread=worker([&session]{audioThread(&session);},4);
      session.videoThread=worker([&session]{videoThread(&session);},5);
'''+s(5407,5411)+'''
  }
}
namespace desk {
  using namespace stream;
  static std::mutex gate;
  static std::shared_ptr<session_t> current;
  static std::string granted;
  static std::chrono::steady_clock::time_point until;
  static nlohmann::json last;
  static auto snapshot(session_t& m){
    return nlohmann::json{
      {"running",m.running()},{"play",m.playing.load()},{"auth",m.authenticated.load()},
      {"frames",m.frames.load()},{"bytes",m.encoded.load()},{"sent",m.sent.load()},
      {"opus",m.sounds.load()},{"signal",m.signal.load()},{"inputs",m.inputs.load()},
      {"elapsed",steady_now_ms()-m.created_at_ms},{"kbps",m.measured_bitrate.kbps(steady_now_ms())},
      {"fault",m.fault.load()},{"drops",m.dropped.load()},{"pings",m.pings.load()},
      {"reason",int(m.lifecycle.snapshot().stop_reason)}};
  }
  static void retire(){
    if(!current)return;
    session::stop(*current,session::stop_reason_e::host_terminate);
    session::join(*current);
    last=snapshot(*current);
    current.reset();
  }
  void end_stream(){
    std::lock_guard lock(gate);
    granted.clear();retire();
  }
  bool permit(const std::string& client,bool enable){
    std::lock_guard lock(gate);
    if(!enable){granted.clear();retire();return true;}
    if(current && current->running())return false;
    retire();
    if(client.empty()||!nvhttp::is_client_enabled(client))return false;
    granted=client;until=std::chrono::steady_clock::now()+60s;last=nullptr;
    return true;
  }
  void poll_media(nlohmann::json& data){
    std::lock_guard lock(gate);
    if(current&&!current->running())retire();
    if(until<=std::chrono::steady_clock::now())granted.clear();
    data["grant"]=current?current->client_cert_uuid:granted;
    data["media"]=current?snapshot(*current):last;
  }
  bool started(uint32_t id){
    std::lock_guard lock(gate);
    return current && current->launch_session_id==id && current->running();
  }
  bool play(uint32_t id){
    std::lock_guard lock(gate);
    if(!current || current->launch_session_id!=id || !current->running() ||
       !nvhttp::is_client_enabled(current->client_cert_uuid))return false;
    current->playing=true;
    return true;
  }
  int begin(rtsp_stream::launch_session_t& launch,stream::config_t& config,const std::string& addr,const std::string& local){
    std::lock_guard lock(gate);
    if(current&&current->running())return 409;
    retire();
    if(granted.empty()||granted!=launch.client_cert_uuid||until<=std::chrono::steady_clock::now()||
       launch.created<std::chrono::steady_clock::time_point(until-60s)||
       !nvhttp::is_client_enabled(granted)||launch.rtsp_peer_address!=addr)return 403;
    granted.clear();
    if(config.controlProtocolType!=13 || (config.encryptionFlagsEnabled&7)!=7 ||
       !(config.mlFeatureFlags&ML_FF_SESSION_ID_V1)||!launch.rtsp_cipher||!launch.setup_audio||
       !launch.setup_control||!launch.setup_video||launch.av_ping_payload.empty())return 461;
    try{
      current=session::alloc(config,launch);
      if(!session::start(*current,addr,local))return 200;
    }catch(...){}
    retire();return 500;
  }
}
'''
    x=x.replace('audio::buffer_t data(size_t(len),bytes);','audio::buffer_t data{size_t(len)};std::copy_n(bytes,len,data.begin());')
    save('stream_media.cpp',x,'src/stream.cpp','src/network.cpp',common+'src/Video.h',common+'src/RtpAudioQueue.h',common+'src/Limelight-internal.h')
    i=source('src/input.cpp')
    iw=source('src/platform/windows/input.cpp')
    x='''#include <windows.h>
#include <cmath>
#include "src/utility.h"
#include <array>
#include <vector>
'''+ml('Input.h',3,67)+'''
#pragma pack(pop)
namespace platf {
  using input_t=int;
  thread_local bool delivered;
'''+pl(379,382)+iw(58,61,676,677,679,679)+'''
    delivered=send==1;
  }
'''+iw(742,763,772,773,780,790,806,807,832,856)+'''
}
namespace desk {
  thread_local std::array<bool,6> mouse_press{};
  thread_local int platf_input{};
'''+source('src/input.h')(68,84)+'''
  };
  struct input_t{touch_port_t touch_port;};
'''+i(773,774,776,776,785,798,756,757,763,764,835,836,845,850,853,858)+'''
    if(width<=0||height<=0)return;
'''+i(859,871,873,874,879,880)+'''
    if(button<1 || button>=mouse_press.size())return;
'''+i(881,888,955,956)+'''
  void release_input(){
    for(size_t b=1;b<mouse_press.size();++b)if(mouse_press[b]){
      platf::button_mouse(platf_input,int(b),true);mouse_press[b]=false;
    }
  }
  bool dispatch(std::vector<uint8_t>& bytes){
    if(bytes.size()<sizeof(NV_INPUT_HEADER))return false;
    auto payload=reinterpret_cast<PNV_INPUT_HEADER>(bytes.data());
    if(util::endian::big(payload->size)!=bytes.size()-4)return false;
    auto input=std::make_shared<input_t>();
    auto& p=input->touch_port;
    p.width=GetSystemMetrics(SM_CXSCREEN);p.height=GetSystemMetrics(SM_CYSCREEN);
    p.env_width=GetSystemMetrics(SM_CXVIRTUALSCREEN);p.env_height=GetSystemMetrics(SM_CYVIRTUALSCREEN);
    if(!p.width||!p.height||!p.env_width||!p.env_height)return false;
    p.offset_x=-GetSystemMetrics(SM_XVIRTUALSCREEN);p.offset_y=-GetSystemMetrics(SM_YVIRTUALSCREEN);
    p.scalar_inv=1;
    platf::delivered=false;
'''+i(2405,2415)+'''
      default:return false;
    }
    return platf::delivered;
  }
}
'''
    x=re.sub(r'passthrough\(input, \(P(NV_\w+)\) payload\);',r'if(bytes.size()!=sizeof(\1))return false;\n        \g<0>',x)
    save('pointer_win.cpp',x,'src/input.cpp','src/input.h','src/platform/windows/input.cpp','src/platform/common.h',common+'src/Input.h')
