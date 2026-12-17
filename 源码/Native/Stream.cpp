// AndroidDesk · Windows platform media bridge. All resources belong to the calling worker.
#include <windows.h>
#include <wrl/client.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mferror.h>
#include <mftransform.h>
#include <wmcodecdsp.h>
#include <codecapi.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <algorithm>
#include <cstring>
#include <cmath>
using Microsoft::WRL::ComPtr;
static void Check(HRESULT hr){ if(FAILED(hr))throw hr; }
struct Apartment {
    HRESULT init=RoInitialize(RO_INIT_MULTITHREADED);
    ~Apartment(){ if(SUCCEEDED(init))RoUninitialize(); }
};
#include "Gpu.h"
struct Video:Apartment {
    GpuStream* gpu=nullptr;
    HRESULT hw=E_FAIL;
    int w=0,h=0,fps=0;
    HDC desktop=nullptr,mem=nullptr;
    HBITMAP bitmap=nullptr;
    HGDIOBJ previous=nullptr;
    unsigned char* rgb=nullptr;
    ComPtr<IMFTransform> mft;
    bool media=false;
    long long frame=0;
    void Start(int width,int height,int rate,int bits){
        Check(init);
        try{gpu=new GpuStream();gpu->Open(width,height,rate,bits);hw=S_OK;return;}
        catch(HRESULT e){hw=e;delete gpu;gpu=nullptr;}
        Check(MFStartup(MF_VERSION,MFSTARTUP_LITE));media=true;
        w=width;h=height;fps=rate;
        Check(CoCreateInstance(CLSID_CMSH264EncoderMFT,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&mft)));
        ComPtr<ICodecAPI> codec;
        if(SUCCEEDED(mft.As(&codec))){
            VARIANT v={};v.vt=VT_BOOL;v.boolVal=VARIANT_TRUE;
            codec->SetValue(&CODECAPI_AVLowLatencyMode,&v);
            v.vt=VT_UI4;v.ulVal=0;
            codec->SetValue(&CODECAPI_AVEncCommonQualityVsSpeed,&v);
            codec->SetValue(&CODECAPI_AVEncMPVDefaultBPictureCount,&v);
            v.ulVal=fps;
            codec->SetValue(&CODECAPI_AVEncMPVGOPSize,&v);
        }
        for(int i=0;i<2;i++){
            ComPtr<IMFMediaType> type;Check(MFCreateMediaType(&type));
            Check(type->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Video));
            Check(type->SetGUID(MF_MT_SUBTYPE,i?MFVideoFormat_NV12:MFVideoFormat_H264));
            Check(MFSetAttributeSize(type.Get(),MF_MT_FRAME_SIZE,w,h));
            Check(MFSetAttributeRatio(type.Get(),MF_MT_FRAME_RATE,fps,1));
            Check(MFSetAttributeRatio(type.Get(),MF_MT_PIXEL_ASPECT_RATIO,1,1));
            Check(type->SetUINT32(MF_MT_INTERLACE_MODE,MFVideoInterlace_Progressive));
            if(i)Check(mft->SetInputType(0,type.Get(),0));
            else{
                Check(type->SetUINT32(MF_MT_AVG_BITRATE,bits));
                Check(type->SetUINT32(MF_MT_MPEG2_PROFILE,eAVEncH264VProfile_Base));
                Check(mft->SetOutputType(0,type.Get(),0));
            }
        }
        Check(mft->ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING,0));
        Check(mft->ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM,0));
        desktop=GetDC(nullptr);mem=CreateCompatibleDC(desktop);
        BITMAPINFO bi={};bi.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);
        bi.bmiHeader.biWidth=w;bi.bmiHeader.biHeight=-h;
        bi.bmiHeader.biPlanes=1;bi.bmiHeader.biBitCount=32;
        bitmap=CreateDIBSection(mem,&bi,DIB_RGB_COLORS,(void**)&rgb,nullptr,0);
        if(!bitmap||!desktop||!mem)throw E_FAIL;
        previous=SelectObject(mem,bitmap);SetStretchBltMode(mem,COLORONCOLOR);
    }
    void Grab(unsigned char* y){
        int sw=GetSystemMetrics(SM_CXSCREEN),sh=GetSystemMetrics(SM_CYSCREEN);
        double scale=std::min((double)w/sw,(double)h/sh);
        int dw=2*(int)std::round(sw*scale/2),dh=2*(int)std::round(sh*scale/2);
        int x=(w-dw)/2,top=(h-dh)/2;
        if(x||top)PatBlt(mem,0,0,w,h,BLACKNESS);
        if(!StretchBlt(mem,x,top,dw,dh,desktop,0,0,sw,sh,SRCCOPY|CAPTUREBLT))throw E_FAIL;
        CURSORINFO cursor={sizeof(CURSORINFO)};
        if(GetCursorInfo(&cursor)&&cursor.flags==CURSOR_SHOWING)
            DrawIconEx(mem,x+cursor.ptScreenPos.x*dw/sw,top+cursor.ptScreenPos.y*dh/sh,cursor.hCursor,22,22,0,nullptr,DI_NORMAL);
        GdiFlush();
        auto uv=y+w*h;
        for(int row=0;row<h;row+=2){
            for(int x=0;x<w;x+=2){
                int i=row*w+x,r=0,g=0,b=0;
                for(int dy=0;dy<2;dy++)for(int dx=0;dx<2;dx++){
                    int index=i+dy*w+dx; auto p=rgb+index*4;
                    y[index]=(66*p[2]+129*p[1]+25*p[0]+4224)>>8;
                    r+=p[2];g+=p[1];b+=p[0];
                }
                *uv++=(131584-38*r-74*g+112*b)>>10;
                *uv++=(131584+112*r-94*g-18*b)>>10;
            }
        }
    }
    int Next(BYTE* out,int max){
        if(gpu)return gpu->Read(out,max);
        ComPtr<IMFSample> sample;ComPtr<IMFMediaBuffer> raw;
        DWORD n=w*h*3/2;
        Check(MFCreateSample(&sample));Check(MFCreateMemoryBuffer(n,&raw));
        BYTE* data;Check(raw->Lock(&data,nullptr,nullptr));
        try{Grab(data);}catch(...){raw->Unlock();throw;}
        Check(raw->Unlock());Check(raw->SetCurrentLength(n));Check(sample->AddBuffer(raw.Get()));
        Check(sample->SetSampleTime(frame*10000000/fps));Check(sample->SetSampleDuration(10000000/fps));frame++;
        Check(mft->ProcessInput(0,sample.Get(),0));
        MFT_OUTPUT_STREAM_INFO info={};Check(mft->GetOutputStreamInfo(0,&info));
        ComPtr<IMFSample> dest;ComPtr<IMFMediaBuffer> buf;
        Check(MFCreateSample(&dest));Check(MFCreateMemoryBuffer(std::max(info.cbSize,(DWORD)max),&buf));
        Check(dest->AddBuffer(buf.Get()));
        MFT_OUTPUT_DATA_BUFFER output={};output.pSample=dest.Get();
        DWORD flags=0;HRESULT hr=mft->ProcessOutput(0,1,&output,&flags);
        if(output.pEvents)output.pEvents->Release();
        if(hr==MF_E_TRANSFORM_NEED_MORE_INPUT)return 0;
        Check(hr);
        Check(buf->Lock(&data,nullptr,&n));
        if(n>(DWORD)max){buf->Unlock();throw E_FAIL;}
        memcpy(out,data,n);buf->Unlock();return (int)n;
    }
    ~Video(){
        delete gpu;
        if(mem&&previous)SelectObject(mem,previous);
        if(bitmap)DeleteObject(bitmap);
        if(mem)DeleteDC(mem);
        if(desktop)ReleaseDC(nullptr,desktop);
        mft.Reset();if(media)MFShutdown();
    }
};
struct Audio:Apartment {
    ComPtr<IAudioClient> client;ComPtr<IAudioCaptureClient> capture;
    void Start(){
        Check(init);
        ComPtr<IMMDeviceEnumerator> devices;ComPtr<IMMDevice> device;
        Check(CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,IID_PPV_ARGS(&devices)));
        Check(devices->GetDefaultAudioEndpoint(eRender,eConsole,&device));
        Check(device->Activate(__uuidof(IAudioClient),CLSCTX_ALL,nullptr,(void**)client.GetAddressOf()));
        WAVEFORMATEX format={WAVE_FORMAT_PCM,2,48000,192000,4,16,0};
        Check(client->Initialize(AUDCLNT_SHAREMODE_SHARED,AUDCLNT_STREAMFLAGS_LOOPBACK|AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM|AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY,2000000,0,&format,nullptr));
        Check(client->GetService(IID_PPV_ARGS(&capture)));Check(client->Start());
    }
    int Next(BYTE* out,int max){
        UINT32 frames=0;Check(capture->GetNextPacketSize(&frames));if(!frames)return 0;
        BYTE* data;DWORD flags;Check(capture->GetBuffer(&data,&frames,&flags,nullptr,nullptr));
        int n=frames*4;
        if(n>max){capture->ReleaseBuffer(frames);throw E_FAIL;}
        if(flags&AUDCLNT_BUFFERFLAGS_SILENT)memset(out,0,n);else memcpy(out,data,n);
        Check(capture->ReleaseBuffer(frames));return n;
    }
    ~Audio(){if(client)client->Stop();}
};
#define API extern "C" __declspec(dllexport) int
#include "Touch.h"
API DesktopHz(){
    DEVMODEW mode={};mode.dmSize=sizeof(mode);
    return EnumDisplaySettingsW(nullptr,ENUM_CURRENT_SETTINGS,&mode)?(int)mode.dmDisplayFrequency:0;
}
API VideoEngine(Video* p){return p->hw;}
API BeginVideo(Video** ptr,int w,int h,int fps,int bits){
    *ptr=nullptr;try{*ptr=new Video;(*ptr)->Start(w,h,fps,bits);return 0;}
    catch(HRESULT hr){delete *ptr;*ptr=nullptr;return hr;}catch(...){delete *ptr;*ptr=nullptr;return E_FAIL;}
}
API BeginAudio(Audio** ptr){
    *ptr=nullptr;try{*ptr=new Audio;(*ptr)->Start();return 0;}
    catch(HRESULT hr){delete *ptr;*ptr=nullptr;return hr;}catch(...){delete *ptr;*ptr=nullptr;return E_FAIL;}
}
API ReadMedia(void* ptr,int audio,BYTE* out,int max){
    try{return audio?((Audio*)ptr)->Next(out,max):((Video*)ptr)->Next(out,max);}
    catch(HRESULT hr){return hr;}catch(...){return E_FAIL;}
}
API EndMedia(void* ptr,int audio){if(audio)delete (Audio*)ptr;else delete (Video*)ptr;return 0;}


// Versioned C ABI. One owner thread per handle, including final release.
API DeskCoreVersion(){return 1;}
API DeskOpenVideoV1(Video** ptr,int w,int h,int fps,int kbps,int codec,int capture,HMONITOR output){
    if(!ptr)return E_POINTER;
    *ptr=nullptr;
    if(w<2||h<2||w>16384||h>16384||(w|h)&1||fps<1||fps>1000||kbps<1||kbps>800000||
       codec<0||codec>2||capture<0||capture>2)return E_INVALIDARG;
    try{
        auto v=std::make_unique<Video>();Check(v->init);
        v->gpu=new GpuStream();
        v->gpu->Open(w,h,fps,kbps*1000,codec,capture,output);
        v->hw=S_OK;*ptr=v.release();return S_OK;
    }catch(HRESULT hr){return hr;}catch(...){return E_FAIL;}
}
API DeskRateV1(Video* v,int kbps){
    if(!v||!v->gpu||kbps<1||kbps>800000)return E_INVALIDARG;
    try{return v->gpu->ChangeBitrate(kbps)?S_OK:E_FAIL;}catch(...){return E_FAIL;}
}
API DeskMetricsV1(Video* v,uint64_t* output,int count){
    if(!v||!v->gpu||!output||count<12)return E_INVALIDARG;
    try{
        auto& g=*v->gpu;
        output[0]=g.sourceW;output[1]=g.sourceH;output[2]=g.w;output[3]=g.h;
        output[4]=g.targetFps;output[5]=g.budget->applied().encoder_kbps;
        output[6]=g.format;output[7]=g.wgc?2:1;output[8]=g.sdk;
        output[9]=g.frame;output[10]=g.produced;output[11]=g.bytes.kbps(GetTickCount64());
        return S_OK;
    }catch(...){return E_FAIL;}
}
