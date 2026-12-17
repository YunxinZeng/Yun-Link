// SPDX-License-Identifier: GPL-3.0-only
// Bind the Foundation D3D11 factory to the RTSP monitor. Do not submit dummy frames.
#include "src/platform/windows/display.h"
#include "src/nvenc/win/nvenc_dynamic_factory.h"
#include "src/globals.h"

#include "src/logging.h"
#include <atomic>
#include "ShardCheck.h"
#include "src/colors.inl"
#include "src/convert.inl"
#include "src/verify_luma.inl"

namespace desk {
static std::atomic<ULONGLONG> expires{0};
bool armed() noexcept {
    return expires.load()>GetTickCount64();
}
void arm(bool enable) noexcept {
    expires.store(enable ? GetTickCount64()+30000 : 0);
}
static int encode_desktop(platf::dxgi::display_base_t& display,const video::config_t& monitor,
                          nvenc::nvenc_d3d11& encoder,const video::sunshine_colorspace_t& colors,ShardCheck& stats) {
    platf::dxgi::duplication_t duplication;
    if(duplication.init(&display,monitor)) return -11;
    DXGI_OUTDUPL_FRAME_INFO info{};
    platf::dxgi::resource_t resource;
    const auto limit=GetTickCount64()+900;
    do {
        resource.reset();
        auto status=duplication.next_frame(info,std::chrono::milliseconds(180),&resource);
        if(status==platf::capture_e::timeout)continue;
        if(status!=platf::capture_e::ok || !resource) return -12;
        if(platf::dxgi::desktop_update(info))break;
    } while(GetTickCount64()<limit);
    if(!resource || !platf::dxgi::desktop_update(info))return -20;
    platf::dxgi::texture2d_t texture;
    if(FAILED(resource->QueryInterface(IID_ID3D11Texture2D,(void**)&texture)))return -13;
    D3D11_TEXTURE2D_DESC desc{};
    texture->GetDesc(&desc);
    if(desc.Width!=monitor.width || desc.Height!=monitor.height)return -14;
    if(!platf::dxgi::native_conversion{}.convert_native(display,texture.get(),encoder.get_input_texture(),colors))return -15;
    if(duplication.release_frame()!=platf::capture_e::ok)return -16;
    const int range=platf::dxgi::verify_luma(display,encoder.get_input_texture());
    if(range<0)return range;
    if(range==0)return -21;
    const auto packet=encoder.encode_frame(0,true);
    if(packet.data.empty() || !packet.idr)return -17;
    try {
        if(!check_shards({reinterpret_cast<const char*>(packet.data.data()),packet.data.size()},stats))return -22;
    }catch(...){return -22;}
    return static_cast<int>(packet.data.size());
}
int configure(const video::config_t& monitor,ShardCheck *stats=nullptr) noexcept try {
    const auto deadline=stats?expires.exchange(0):0;
    if (monitor.videoFormat<0 || monitor.videoFormat>2 || monitor.dynamicRange ||
        monitor.chromaSamplingType || monitor.width<1 || monitor.height<1 ||
        monitor.width>D3D11_REQ_TEXTURE2D_U_OR_V_DIMENSION || monitor.height>D3D11_REQ_TEXTURE2D_U_OR_V_DIMENSION ||
        monitor.framerate<1 || monitor.bitrate<1 || monitor.frameRateDen<1 ||
        monitor.slicesPerFrame<1 || monitor.numRefFrames<0) return -1;
    platf::dxgi::display_base_t display{};
    MONITORINFOEXW primary{};
    primary.cbSize=sizeof primary;
    if(!GetMonitorInfoW(MonitorFromPoint(POINT{0,0},MONITOR_DEFAULTTOPRIMARY),&primary) ||
       display.init(primary.szDevice))return -2;
    const auto factory=nvenc::nvenc_dynamic_factory::get();
    if(!factory) return -3;
    auto encoder=factory->create_nvenc_d3d11_native(display.device.get());
    nvenc::nvenc_config options{};
    auto colors=video::colorspace_from_client_config(monitor,false);
    if(!encoder || !encoder->create_encoder(options,monitor,
        colors,platf::pix_fmt_e::nv12,true)) return -4;
    auto texture=encoder->get_input_texture();
    if(!texture) return -5;
    D3D11_TEXTURE2D_DESC desc{};
    texture->GetDesc(&desc);
    if(desc.Width!=unsigned(monitor.width) || desc.Height!=unsigned(monitor.height) ||
        desc.Format!=DXGI_FORMAT_NV12) return -6;
    if(stats && deadline>GetTickCount64())stats->frameBytes=encode_desktop(display,monitor,*encoder,colors,*stats);
    return static_cast<int>(factory->sdk_version());
} catch (...) {return -7;}

unsigned probe() noexcept {
    const unsigned modes[]={SCM_H264, SCM_HEVC, SCM_AV1_MAIN8};
    video::config_t test{};
    test.width=1920; test.height=1080; test.framerate=test.frameRateNum=60;
    test.frameRateDen=1; test.bitrate=20000; test.slicesPerFrame=test.numRefFrames=1;
    unsigned mask=0;
    for(int n=0;n<3;++n) {
        test.videoFormat=n;
        if(configure(test)>0) mask|=modes[n];
    }
    return mask;
}
}

#include "DeskCapture.h"

namespace desk {
void capture_video(const video::config_t& monitor,Picture& output) {
    platf::dxgi::display_base_t display{};
    MONITORINFOEXW primary{};
    primary.cbSize=sizeof primary;
    if(!GetMonitorInfoW(MonitorFromPoint(POINT{0,0},MONITOR_DEFAULTTOPRIMARY),&primary) ||
       display.init(primary.szDevice))return;
    const auto factory=nvenc::nvenc_dynamic_factory::get();
    if(!factory)return;
    auto encoder=factory->create_nvenc_d3d11_native(display.device.get());
    nvenc::nvenc_config options{};
    auto colors=video::colorspace_from_client_config(monitor,false);
    if(!encoder || !encoder->create_encoder(options,monitor,colors,platf::pix_fmt_e::nv12,true))return;
    platf::dxgi::duplication_t duplication;
    if(duplication.init(&display,monitor))return;

    platf::dxgi::native_conversion conversion;
    bool available=false,loaded=false;
    std::chrono::steady_clock::time_point timestamp;
    auto acquire=[&](bool force){
        available=false;
        DXGI_OUTDUPL_FRAME_INFO info{};
        platf::dxgi::resource_t resource;
        auto status=duplication.next_frame(info,std::chrono::milliseconds(80),&resource);
        timestamp=std::chrono::steady_clock::now();
        if(status==platf::capture_e::timeout){available=loaded;return true;}
        if(status!=platf::capture_e::ok||!resource)return false;
        if(!platf::dxgi::desktop_update(info)){available=force&&loaded;return true;}
        platf::dxgi::texture2d_t texture;
        if(FAILED(resource->QueryInterface(IID_ID3D11Texture2D,(void**)&texture)))return false;
        D3D11_TEXTURE2D_DESC desc{};
        texture->GetDesc(&desc);
        if(desc.Width!=monitor.width||desc.Height!=monitor.height)return false;
        if(!conversion.convert_native(display,texture.get(),encoder->get_input_texture(),colors))return false;
        loaded=available=true;
        return duplication.release_frame()==platf::capture_e::ok;
    };
#include "src/frame_loop.inl"
}
}
