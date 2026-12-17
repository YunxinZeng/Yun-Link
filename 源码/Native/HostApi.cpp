// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk ABI. Synchronous calls, one owner per pairing attempt, no sockets. Only explicitly requested test-state IO.
// All buffers are caller-owned. Only the originating module destroys opaque handles.
#include "src/rtsp.h"
#include "src/rtsp_limits.h"
#include "src/launch_session_manager.h"
#include "src/nvhttp.h"
#include "src/clipboard_bridge.h"
#include "src/streaming/fec.h"
#include "src/video.h"
#include <boost/property_tree/xml_parser.hpp>
#include <sstream>
#include <cstring>
extern "C" {
#include "moonlight-common-c/src/Rtsp.h"
}
#define API extern "C" __declspec(dllexport)
namespace rtsp_stream {
  bool announce_video_request(PRTSP_MESSAGE, video::config_t &, int &, int &, unsigned, bool, unsigned, int);
}
struct RequestV1 {
    int width, height, fps, configuredKbps, maximumKbps, numerator, denominator, format, dynamicRange, budgetKbps, initialFec;
};
static int readAnnounce(char* bytes, int length, unsigned hostFec, int ceiling, RequestV1* result, int size, video::config_t &monitor) noexcept try {
    if (hostFec > 100 || ceiling < 0 || !bytes || !result || size != sizeof(RequestV1) || length <= 0 ||
        !rtsp_stream::rtsp_message_fits(rtsp_stream::RTSP_MAX_MESSAGE_SIZE,0,0,length)) return -1;
    RTSP_MESSAGE request{};
    if (parseRtspMessage(&request, bytes, length) != RTSP_ERROR_SUCCESS) return -2;
    auto cleanup = util::fail_guard([&]{ freeMessage(&request); });
    if (request.type != TYPE_REQUEST || !request.message.request.command ||
        std::strcmp(request.message.request.command,"ANNOUNCE") || !request.payload || request.payloadLength <= 0) return -3;
    int requested = 0, maximum = 0;
    if (!rtsp_stream::announce_video_request(&request,monitor,requested,maximum,hostFec,false,hostFec,ceiling)) return -4;
    *result = {monitor.width,monitor.height,monitor.framerate,requested,maximum,
               monitor.frameRateNum,monitor.frameRateDen,monitor.videoFormat,monitor.dynamicRange,monitor.bitrate,
               int(monitor.bitrate_budget->applied().fec_percentage)};
    return 0;
} catch (...) { return -5; }

API int __cdecl DeskReadAnnounceV1(char* bytes, int length, unsigned hostFec, int ceiling, RequestV1* result, int size) noexcept {
    video::config_t monitor{};
    return readAnnounce(bytes,length,hostFec,ceiling,result,size,monitor);
}

API int __cdecl DeskPlanFecV1(unsigned data, unsigned percentage, unsigned minimum, unsigned* parity) noexcept try {
    if (!parity || !data || data > video_fec::max_data_shards_per_frame ||
        percentage > video_fec::max_client_percentage || minimum > video_fec::max_data_shards_per_block) return -1;
    auto frame = video_fec::plan(data,percentage,minimum);
    if (!frame || frame->skipped) return -2;
    *parity = 0;
    for (size_t n=0;n<frame->count;++n) *parity += frame->blocks[n].parity;
    return int(frame->count);
} catch (...) { return -3; }

struct Attempt {
    nvhttp::pairing_context server;
    nvhttp::pair_session_t session;
};
// Offline integration only. Handshake alone never persists trust. Test store writes require a separate call.
API Attempt* __cdecl DeskTestPairOpenV1() noexcept try {
    auto a = std::make_unique<Attempt>();
    a->server.credentials = crypto::gen_creds("AndroidDesk isolated test",2048);
    if (!crypto::x509(a->server.credentials.x509) || !crypto::pkey(a->server.credentials.pkey)) return nullptr;
    return a.release();
} catch (...) { return nullptr; }
API void __cdecl DeskTestPairCloseV1(Attempt* a) noexcept { delete a; }
API int __cdecl DeskTestPairVerifiedV1(const Attempt* a) noexcept {
    return a && a->server.closed && !a->server.verified_client_cert.empty();
}
API int __cdecl DeskTestPersistV1(const Attempt* a, const wchar_t* folder) noexcept try {
    if (!folder || !DeskTestPairVerifiedV1(a)) return 0;
    return nvhttp::remember_verified(folder,a->server.verified_client_cert) ? 1 : -1;
} catch (...) { return -2; }
API int __cdecl DeskTestLookupV1(const wchar_t* folder,const char* pem,int revoke) noexcept try {
    if (!folder || !pem) return -5;
    return nvhttp::check_persisted(folder,pem,revoke!=0);
} catch (...) { return -6; }
API int __cdecl DeskTestPairStepV1(Attempt* a, int step, const char* value, const char* salt,
                                   const char* pin, char* output, int capacity) noexcept try {
    if (!a || !value || !output || capacity <= 0 || (a->server.closed && step!=5)) return -1;
    auto &ctx=a->server;
    auto &sess=a->session;
    nvhttp::pt::ptree tree;
    if (step==5) {
        if (!DeskTestPairVerifiedV1(a)) return -7;
        ctx.pairchallenge(tree);
    } else {
        const std::string text(value);
        if (text.empty() || text.size()>16384 || text.size()%2 || text.find_first_not_of("abcdefABCDEF0123456789")!=std::string::npos) return -2;
        const auto decoded=util::from_hex_vec(text,true);
        switch(step) {
        case 1:
            if (!salt || !pin || std::strlen(salt)!=32 || std::strspn(salt,"abcdefABCDEF0123456789")!=32 || !crypto::x509(decoded)) return -3;
            sess.client.cert=decoded;
            sess.async_insert_pin.salt=salt;
            ctx.getservercert_checked(sess,tree,pin,"AndroidDesk");
            break;
        case 2: ctx.clientchallenge(sess,tree,decoded); break;
        case 3: ctx.serverchallengeresp(sess,tree,decoded); break;
        case 4: ctx.clientpairingsecret(sess,tree,decoded); break;
        default: return -4;
        }
    }
    std::ostringstream xml;
    nvhttp::pt::write_xml(xml,tree);
    const auto body=xml.str();
    if (body.size() >= size_t(capacity)) return -5;
    std::memcpy(output,body.c_str(),body.size()+1);
    return int(body.size());
} catch (...) { if (a) a->server.closed=true; return -6; }

// In-process lifecycle regression. Only called by the isolated WPF verifier.
API int __cdecl DeskTestHostV1() noexcept try {
    using namespace std::chrono_literals;
    using namespace rtsp_stream;
    launch_session_manager_t tickets;
    const auto now=launch_session_manager_t::clock_t::now();
    auto s=std::make_shared<launch_session_t>();
    s->id=7;
    s->client_cert_uuid="test-identity";
    s->rtsp_peer_address="127.0.0.1";
    if (tickets.register_session(s,5s,now)!=launch_ticket_register_e::accepted) return 1;
    if (tickets.claim_plaintext("127.0.0.2",now)) return 2;
    if (tickets.claim_plaintext(s->rtsp_peer_address,now)!=s || tickets.claim_plaintext(s->rtsp_peer_address,now)!=s) return 3;
    if (!tickets.release(s->id,5s,now) || !tickets.release(s->id,5s,now) || tickets.release(s->id,5s,now) || tickets.claim_plaintext(s->rtsp_peer_address,now)!=s) return 4;
    if (!tickets.activate(s->id) || tickets.size(now)) return 5;
    if (tickets.register_session(s,5s,now)!=launch_ticket_register_e::accepted || tickets.size(now+6s)) return 6;
    auto &bridge=clipboard_bridge::bridge_t::instance();
    const clipboard_bridge::payload_t test{0x41,0,0x42,0xff};
    bool received=false;
    bridge.session_started(s->id);
    auto cleanup=util::fail_guard([&]{bridge.set_inbound_sink({}); bridge.session_stopped(s->id);});
    bridge.set_inbound_sink([&](auto sid,const auto &bytes){received=sid==s->id && bytes==test;});
    if (!bridge.on_inbound(s->id,test) || !received) return 7;
    bridge.enqueue_outbound(s->id,test);
    std::deque<clipboard_bridge::outbound_msg_t> out;
    bridge.drain_outbound(out);
    return out.size()==1 && out.front().target==s->id && out.front().bytes==test ? 0 : 8;
} catch (...) { return -1; }

// Inspect the texture metadata only. Do not map, copy or store the user's frame.
#include "src/platform/windows/display.h"
API int __cdecl DeskTestDuplicationV1(unsigned *width, unsigned *height, unsigned *format) noexcept try {
    if (!width || !height || !format) return -1;
    platf::dxgi::display_base_t display{};
    if (display.init(L"")) return -2;
    platf::dxgi::duplication_t duplication;
    if (duplication.init(&display,video::config_t{})) return -3;
    DXGI_OUTDUPL_FRAME_INFO info{};
    platf::dxgi::resource_t resource;
    const auto status=duplication.next_frame(info,std::chrono::milliseconds(1500),&resource);
    if (status!=platf::capture_e::ok) return -10-int(status);
    platf::dxgi::texture2d_t texture;
    if (FAILED(resource->QueryInterface(IID_ID3D11Texture2D,(void**)&texture))) return -4;
    D3D11_TEXTURE2D_DESC desc{};
    texture->GetDesc(&desc);
    *width=desc.Width;
    *height=desc.Height;
    *format=desc.Format;
    return duplication.release_frame()==platf::capture_e::ok ? 0 : -5;
} catch (...) { return -6; }

#include "src/nvenc/win/nvenc_dynamic_factory.h"
// Pass the actual Foundation ANNOUNCE config object to Foundation NVENC.
// This isolated test submits one synthetic NV12 frame. No display texture is read.
API int __cdecl DeskTestNvencV1(char* bytes, int length, int* sdk, unsigned* encodedBytes, int* budget, unsigned char* packetBuffer, unsigned capacity) noexcept try {
    if (!packetBuffer || !sdk || !encodedBytes || !budget) return -1;
    video::config_t monitor{};
    RequestV1 request{};
    if (readAnnounce(bytes,length,20,0,&request,sizeof(request),monitor)) return -2;
    if (monitor.width!=3440 || monitor.height!=1440 || monitor.framerate!=165 ||
        monitor.videoFormat<0 || monitor.videoFormat>2 || monitor.dynamicRange!=0 || monitor.chromaSamplingType!=0 ||
        request.configuredKbps!=85000 || monitor.slicesPerFrame!=1 || monitor.numRefFrames!=1) return -3;
    platf::dxgi::display_base_t display{};
    if(display.init(L"")) return -4;
    const auto factory=nvenc::nvenc_dynamic_factory::get();
    if(!factory) return -5;
    *sdk=static_cast<int>(factory->sdk_version());
    auto encoder=factory->create_nvenc_d3d11_native(display.device.get());
    nvenc::nvenc_config options{};
    if(!encoder || !encoder->create_encoder(options,monitor,{video::colorspace_e::rec709,false,8},platf::pix_fmt_e::nv12,true)) return -6;
    *budget=monitor.bitrate;
    auto texture=encoder->get_input_texture();
    if(!texture) return -7;
    D3D11_TEXTURE2D_DESC desc{};
    texture->GetDesc(&desc);
    if(desc.Width!=unsigned(monitor.width) || desc.Height!=unsigned(monitor.height) || desc.Format!=DXGI_FORMAT_NV12) return -8;
    const size_t pixels=size_t(desc.Width)*desc.Height;
    std::vector<uint8_t> black(pixels+pixels/2,128);
    std::fill_n(black.begin(),pixels,16);
    display.device_ctx->UpdateSubresource(texture,0,nullptr,black.data(),desc.Width,0);
    const auto packet=encoder->encode_frame(0,true);
    *encodedBytes=unsigned(packet.data.size());
    if (!*encodedBytes || !packet.idr || packet.data.size()>capacity) return -9;
    std::memcpy(packetBuffer,packet.data.data(),packet.data.size());
    return 0;
} catch (...) { return -10; }

