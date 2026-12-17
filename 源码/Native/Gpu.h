// AndroidDesk. Desktop Duplication -> D3D11 video processor -> NVENC.
// Does not change monitor state. The only loaded encoder module is the display driver's system DLL.
#include <dxgi1_2.h>
#include <d3d11.h>
#include "src/nvenc/win/nvenc_dynamic_factory.h"
#include "src/streaming/bitrate.h"
#include "src/streaming/measured_bitrate.h"
#pragma comment(lib,"dxgi.lib")
#pragma comment(lib,"d3d11.lib")
#include "Capture.h"
struct GpuStream {
    std::unique_ptr<desk::Wgc> wgc;
    int format=0, targetFps=0;
    UINT sourceW=0,sourceH=0;
    std::unique_ptr<nvenc::nvenc_d3d11> encoder;
    std::unique_ptr<streaming::bitrate_budget_t> budget;
    streaming::measured_bitrate_window_t bytes;
    uint64_t produced=0;
    int sdk=0;
    ComPtr<ID3D11Device> dev;
    ComPtr<ID3D11DeviceContext> ctx;
    ComPtr<IDXGIOutputDuplication> dup;
    ComPtr<ID3D11VideoDevice> vdev;
    ComPtr<ID3D11VideoContext> vctx;
    ComPtr<ID3D11VideoProcessorEnumerator> enumerator;
    ComPtr<ID3D11VideoProcessor> processor;
    ComPtr<ID3D11Texture2D> bgra,nv12;
    ComPtr<ID3D11VideoProcessorInputView> source;
    ComPtr<ID3D11VideoProcessorOutputView> target;
    ~GpuStream(){wgc.reset();encoder.reset();}
    unsigned w=0,h=0,frame=0;
    bool captured=false;
    ULONGLONG lastEncode=0;
    DWORD waitMs=8;
    void Open(unsigned width,unsigned height,unsigned rate,unsigned bits,int codec=0,int capture=0,HMONITOR selected=nullptr){
        format=codec;targetFps=rate;
        if(!selected)selected=MonitorFromPoint({0,0},MONITOR_DEFAULTTOPRIMARY);
        w=width;h=height;waitMs=std::max<DWORD>(1,1000/rate);
        ComPtr<IDXGIFactory1> factory;
        Check(CreateDXGIFactory1(IID_PPV_ARGS(&factory)));
        ComPtr<IDXGIAdapter1> adapter;ComPtr<IDXGIOutput1> monitor;
        ComPtr<IDXGIAdapter1> first;
        for(UINT i=0;!monitor;i++){
            adapter.Reset();
            if(FAILED(factory->EnumAdapters1(i,&adapter)))break;
            DXGI_ADAPTER_DESC1 ad={};Check(adapter->GetDesc1(&ad));if(ad.VendorId!=0x10de)continue;
            if(!first)first=adapter;
            for(UINT j=0;;j++){
                ComPtr<IDXGIOutput> candidate;
                if(FAILED(adapter->EnumOutputs(j,&candidate)))break;
                DXGI_OUTPUT_DESC desk{};Check(candidate->GetDesc(&desk));
                if(!desk.AttachedToDesktop||desk.Monitor!=selected||desk.Rotation!=DXGI_MODE_ROTATION_IDENTITY)continue;
                Check(candidate.As(&monitor));break;
            }
        }
        if(!monitor)adapter=first;
        if(!adapter)throw E_NOINTERFACE;
        Check(D3D11CreateDevice(adapter.Get(),D3D_DRIVER_TYPE_UNKNOWN,nullptr,D3D11_CREATE_DEVICE_VIDEO_SUPPORT|D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,&dev,nullptr,&ctx));
        HRESULT hr=E_NOINTERFACE;
        if(monitor&&capture!=2)hr=desk::Duplicate(monitor.Get(),dev.Get(),&dup);
        if(FAILED(hr)){
            if(capture==1)throw hr;
            wgc=std::make_unique<desk::Wgc>();
            wgc->Open(dev.Get(),selected,sourceW,sourceH);
        }else{
            DXGI_OUTDUPL_DESC d{};dup->GetDesc(&d);
            sourceW=d.ModeDesc.Width;sourceH=d.ModeDesc.Height;
        }
        Check(dev.As(&vdev));Check(ctx.As(&vctx));
        D3D11_VIDEO_PROCESSOR_CONTENT_DESC desc={};
        desc.InputFrameFormat=D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE;
        desc.InputWidth=sourceW;desc.InputHeight=sourceH;
        desc.OutputWidth=w;desc.OutputHeight=h;desc.InputFrameRate={rate,1};desc.OutputFrameRate={rate,1};
        desc.Usage=D3D11_VIDEO_USAGE_PLAYBACK_NORMAL;
        Check(vdev->CreateVideoProcessorEnumerator(&desc,&enumerator));
        Check(vdev->CreateVideoProcessor(enumerator.Get(),0,&processor));
        D3D11_TEXTURE2D_DESC t={};t.MipLevels=t.ArraySize=t.SampleDesc.Count=1;
        t.Format=DXGI_FORMAT_B8G8R8A8_UNORM;t.Width=desc.InputWidth;t.Height=desc.InputHeight;
        t.BindFlags=D3D11_BIND_RENDER_TARGET|D3D11_BIND_SHADER_RESOURCE;
        Check(dev->CreateTexture2D(&t,nullptr,&bgra));
        auto factoryNV=nvenc::nvenc_dynamic_factory::get();
        if(!factoryNV)throw E_NOINTERFACE;
        sdk=static_cast<int>(factoryNV->sdk_version());
        encoder=factoryNV->create_nvenc_d3d11_native(dev.Get());
        budget=std::make_unique<streaming::bitrate_budget_t>(bits/1000,0,0,0,0,false);
        video::config_t session{};
        session.width=w;session.height=h;session.framerate=rate;
        session.videoFormat=codec;session.slicesPerFrame=1;
        session.bitrate=budget->applied().encoder_kbps;
        nvenc::nvenc_config options{};
        options.two_pass=nvenc::nvenc_two_pass::automatic;
        if(!encoder || !encoder->create_encoder(options,session,{video::colorspace_e::rec709,false,8},platf::pix_fmt_e::nv12,false))throw E_FAIL;
        nv12=encoder->get_input_texture();
        if(!nv12)throw E_POINTER;
        D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC in={};in.ViewDimension=D3D11_VPIV_DIMENSION_TEXTURE2D;
        Check(vdev->CreateVideoProcessorInputView(bgra.Get(),enumerator.Get(),&in,&source));
        D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC out={};out.ViewDimension=D3D11_VPOV_DIMENSION_TEXTURE2D;
        Check(vdev->CreateVideoProcessorOutputView(nv12.Get(),enumerator.Get(),&out,&target));
        vctx->VideoProcessorSetStreamFrameFormat(processor.Get(),0,D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE);
        vctx->VideoProcessorSetStreamAutoProcessingMode(processor.Get(),0,FALSE);
        double scale=std::min((double)w/desc.InputWidth,(double)h/desc.InputHeight);
        int dw=2*(int)std::round(desc.InputWidth*scale/2),dh=2*(int)std::round(desc.InputHeight*scale/2);
        LONG x=((int)w-dw)/2,y=((int)h-dh)/2;
        RECT dest{x,y,x+dw,y+dh};
        vctx->VideoProcessorSetStreamDestRect(processor.Get(),0,TRUE,&dest);
        D3D11_VIDEO_COLOR black={};black.RGBA.A=1;
        vctx->VideoProcessorSetOutputBackgroundColor(processor.Get(),FALSE,&black);
    }
    bool ChangeBitrate(int kbps){
        budget->request(kbps);
        auto pending=budget->pending(GetTickCount64());
        if(!pending)return kbps==budget->applied().encoder_kbps;
        if(!encoder->set_bitrate(pending->encoder_kbps))return false;
        budget->commit(*pending);return true;
    }
    int Read(BYTE* data,int limit){
        DXGI_OUTDUPL_FRAME_INFO info={};ComPtr<IDXGIResource> image;
        DWORD wait=captured?waitMs:100;
        HRESULT hr=wgc?wgc->Copy(ctx.Get(),bgra.Get(),wait):dup->AcquireNextFrame(wait,&info,&image);
        if(hr==DXGI_ERROR_WAIT_TIMEOUT){
            // Do not re-encode the same desktop at full rate. A heartbeat drains the decoder on idle screens.
            if(!captured||GetTickCount64()-lastEncode<1000)return 0;
        }
        else{
            Check(hr);
            if(!wgc){
            ComPtr<ID3D11Texture2D> screen;
            if(SUCCEEDED(image.As(&screen))){
                ctx->CopyResource(bgra.Get(),screen.Get());
                captured=true;
            }
            Check(dup->ReleaseFrame());
            }else captured=true;
            if(!captured)return 0;
            D3D11_VIDEO_PROCESSOR_STREAM stream={};stream.Enable=TRUE;stream.pInputSurface=source.Get();
            Check(vctx->VideoProcessorBlt(processor.Get(),target.Get(),frame,1,&stream));
            ctx->Flush();
        }
        auto packet=encoder->encode_frame(frame,frame==0);
        if(packet.data.empty())throw E_FAIL;
        if(packet.data.size()>(size_t)limit)throw E_OUTOFMEMORY;
        memcpy(data,packet.data.data(),packet.data.size());
        lastEncode=GetTickCount64();
        frame++;produced+=packet.data.size();bytes.add_bytes(packet.data.size(),lastEncode);
        return static_cast<int>(packet.data.size());
    }
};
