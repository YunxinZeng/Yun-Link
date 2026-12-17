// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk port from Foundation 92e8a850 src/platform/windows/display_{base,wgc}.cpp
// Monitor capture only. Keep OS permission, secure desktop and border policies intact.
#pragma once
#include <dxgi1_5.h>
#include <thread>
#include <mutex>
#include <condition_variable>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#pragma comment(lib,"windowsapp.lib")

namespace desk {
namespace capture = winrt::Windows::Graphics::Capture;
namespace direct = winrt::Windows::Graphics::DirectX;
using Frame = capture::Direct3D11CaptureFrame;
using Pool = capture::Direct3D11CaptureFramePool;
struct Mailbox {
    std::mutex mutex;
    std::condition_variable ready;
    Frame frame{nullptr};
    HRESULT error=S_OK;
    bool closing=false;
};
class Wgc {
    winrt::event_token token{};
    capture::GraphicsCaptureItem item{nullptr};
    Pool pool{nullptr};
    capture::GraphicsCaptureSession session{nullptr};
    std::shared_ptr<Mailbox> box=std::make_shared<Mailbox>();
public:
    ~Wgc() {
        {std::lock_guard lock(box->mutex);box->closing=true;box->frame=nullptr;}
        try{if(pool&&token.value)pool.FrameArrived(token);}catch(...){}
        try{if(session)session.Close();}catch(...){}
        try{if(pool)pool.Close();}catch(...){}
    }
    void Open(ID3D11Device* dev,HMONITOR output,UINT& width,UINT& height) {
        try{
            ComPtr<IDXGIDevice> dxgi;
            Check(dev->QueryInterface(IID_PPV_ARGS(&dxgi)));
            winrt::com_ptr<::IInspectable> handle;
            Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi.Get(),handle.put()));
            auto uwp_device=handle.as<direct::Direct3D11::IDirect3DDevice>();
            auto capture_factory=winrt::get_activation_factory<capture::GraphicsCaptureItem,IGraphicsCaptureItemInterop>();

            Check(capture_factory->CreateForMonitor(output,winrt::guid_of<capture::IGraphicsCaptureItem>(),winrt::put_abi(item)));
            auto item_size=item.Size();
            width=item_size.Width;height=item_size.Height;
            pool=Pool::CreateFreeThreaded(uwp_device,direct::DirectXPixelFormat::B8G8R8A8UIntNormalized,2,item_size);
            session=pool.CreateCaptureSession(item);
            // Capture the mailbox, never a reference to the streaming worker.
            token=pool.FrameArrived([state=box](Pool const& sender,auto const&) noexcept {
                try{
                    std::lock_guard lock(state->mutex);
                    if(state->closing)return;
                    auto frame=sender.TryGetNextFrame();
                    if(!frame)return;
                    state->frame=std::move(frame);
                }catch(winrt::hresult_error const& e){
                    std::lock_guard lock(state->mutex);state->error=e.code();
                }catch(...){std::lock_guard lock(state->mutex);state->error=E_FAIL;}
                state->ready.notify_one();
            });
            try{session.MinUpdateInterval(4ms);}catch(winrt::hresult_error const&){}
            session.StartCapture();
        }catch(winrt::hresult_error const& e){throw static_cast<HRESULT>(e.code());}
    }
    HRESULT Copy(ID3D11DeviceContext* ctx,ID3D11Texture2D* bgra,DWORD timeout){
        try{
            Frame frame{nullptr};
            {
                std::unique_lock lock(box->mutex);
                if(!box->ready.wait_for(lock,std::chrono::milliseconds(timeout),[this]{return box->frame||FAILED(box->error);}))return DXGI_ERROR_WAIT_TIMEOUT;
                if(FAILED(box->error))return box->error;
                frame=std::move(box->frame);
            }
            auto capture_access=frame.Surface().as<::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess>();
            ComPtr<ID3D11Texture2D> screen;
            Check(capture_access->GetInterface(IID_PPV_ARGS(&screen)));
            D3D11_TEXTURE2D_DESC d{},s{};bgra->GetDesc(&d);screen->GetDesc(&s);
            auto size=frame.ContentSize();
            if(s.Width!=d.Width||s.Height!=d.Height||s.Format!=d.Format||size.Width!=(int)d.Width||size.Height!=(int)d.Height)return DXGI_ERROR_ACCESS_LOST;
            ctx->CopyResource(bgra,screen.Get());
            frame.Close();return S_OK;
        }catch(winrt::hresult_error const& e){return static_cast<HRESULT>(e.code());}
    }
};
// duplication_t::init. Retry mode changes on the selected API only.
inline HRESULT Duplicate(IDXGIOutput1* output,ID3D11Device* dev,IDXGIOutputDuplication** dup) {
    ComPtr<IDXGIOutput5> output5;
    output->QueryInterface(IID_PPV_ARGS(&output5));
    DXGI_FORMAT formats[]={DXGI_FORMAT_B8G8R8A8_UNORM};
    HRESULT status=E_FAIL;
    for(int x=0;x<2;++x) {
        if(x)std::this_thread::sleep_for(200ms);
        status=output5?output5->DuplicateOutput1(dev,0,1,formats,dup):output->DuplicateOutput(dev,dup);
        if(SUCCEEDED(status))break;
    }
    return status;
}
}
