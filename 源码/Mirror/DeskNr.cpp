// LinkDesk D3D12 client for the local Skynizz OptiScaler DLSS-NR forwarder.
// ABI from OptiScaler/shaders/dlssnr/DlssNr_Dx12.cpp and dlssnr/forwarder.
// No proxy DLL, overlay, remote fetch, injection, or driver configuration.
#include <windows.h>
#include <dxgi1_6.h>
#include <d3d12.h>
#include <wrl/client.h>
#include <filesystem>
#include <algorithm>
#include <mutex>
#include <memory>
#include <cstdio>
#include "nr_prepare.h"
#include "nr_resolve.h"

using Microsoft::WRL::ComPtr;
namespace fs=std::filesystem;
namespace {
using Create = void*(*)(const wchar_t*,const wchar_t*,ID3D12Device*,ID3D12GraphicsCommandList*,
                         void*,unsigned,unsigned,int,float,int,float,float,float,int,int);
using Evaluate = int(*)(ID3D12GraphicsCommandList*,void*,void*,ID3D12Resource*,ID3D12Resource*,
                        ID3D12Resource*,ID3D12Resource*,unsigned,unsigned,unsigned,unsigned,
                        int,int,float,int,float,float,float,int,float,float);
using Release = void(*)(void*);
using Init = int(*)(unsigned long long,const wchar_t*,ID3D12Device*,unsigned,const void*);
using Params = int(*)(void**);
using Destroy = int(*)(void*);
using Shutdown = int(*)();
constexpr auto UAV=D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
constexpr auto READ=D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
void check(HRESULT h){if(FAILED(h))throw int(h);}
template<class P> P symbol(HMODULE module,const char* name) {
    auto ptr=GetProcAddress(module,name);if(!ptr)throw -12;
    return reinterpret_cast<P>(ptr);
}
struct Gpu {
    ComPtr<ID3D12Device> device;
    ComPtr<ID3D12CommandQueue> queue;
    ComPtr<ID3D12CommandAllocator> allocator;
    ComPtr<ID3D12GraphicsCommandList> cmd;
    ComPtr<ID3D12Fence> fence;
    ComPtr<ID3D12RootSignature> root;
    ComPtr<ID3D12PipelineState> prepare,resolve;
    ComPtr<ID3D12DescriptorHeap> heap;
    ComPtr<ID3D12Resource> color,depth,motion,result,upload,packed,readback;
    UINT64 ticket=0;
    HANDLE completed=nullptr;
    HMODULE driver=nullptr,plugin=nullptr;
    Create create=nullptr;Evaluate evaluate=nullptr;Release release=nullptr;
    Destroy destroy=nullptr;Shutdown shutdown=nullptr;
    void *parameters=nullptr,*feature=nullptr;
    bool initialized=false;
    unsigned w=0,h=0,frames=0;
    fs::path dir,cache;
    void createDevice(){
        ComPtr<IDXGIFactory6> factory;
        check(CreateDXGIFactory1(IID_PPV_ARGS(&factory)));
        for(UINT i=0;;i++){
            ComPtr<IDXGIAdapter1> a;
            if(FAILED(factory->EnumAdapterByGpuPreference(i,DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE,IID_PPV_ARGS(&a))))break;
            DXGI_ADAPTER_DESC1 d={};a->GetDesc1(&d);
            if(d.VendorId==0x10de && !(d.Flags&DXGI_ADAPTER_FLAG_SOFTWARE) &&
                SUCCEEDED(D3D12CreateDevice(a.Get(),D3D_FEATURE_LEVEL_12_0,IID_PPV_ARGS(&device))))break;
        }
        if(!device)throw -10;
        D3D12_COMMAND_QUEUE_DESC desc={};desc.Type=D3D12_COMMAND_LIST_TYPE_DIRECT;
        check(device->CreateCommandQueue(&desc,IID_PPV_ARGS(&queue)));
        check(device->CreateCommandAllocator(desc.Type,IID_PPV_ARGS(&allocator)));
        check(device->CreateCommandList(0,desc.Type,allocator.Get(),nullptr,IID_PPV_ARGS(&cmd)));
        check(cmd->Close());
        check(device->CreateFence(0,D3D12_FENCE_FLAG_NONE,IID_PPV_ARGS(&fence)));
        completed=CreateEventW(nullptr,FALSE,FALSE,nullptr);
        if(!completed)throw -11;
        D3D12_DESCRIPTOR_HEAP_DESC table={D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV,4,D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE,0};
        check(device->CreateDescriptorHeap(&table,IID_PPV_ARGS(&heap)));
        D3D12_DESCRIPTOR_RANGE range={D3D12_DESCRIPTOR_RANGE_TYPE_UAV,4,0,0,0};
        D3D12_ROOT_PARAMETER slots[4]={};
        slots[0].ParameterType=D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS;
        slots[0].Constants={0,0,8};
        slots[1].ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV;
        slots[1].Descriptor={0,0};
        slots[2].ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE;
        slots[2].DescriptorTable={1,&range};
        slots[3].ParameterType=D3D12_ROOT_PARAMETER_TYPE_UAV;
        slots[3].Descriptor={4,0};
        D3D12_ROOT_SIGNATURE_DESC signature={4,slots,0,nullptr,D3D12_ROOT_SIGNATURE_FLAG_NONE};
        ComPtr<ID3DBlob> blob,error;
        check(D3D12SerializeRootSignature(&signature,D3D_ROOT_SIGNATURE_VERSION_1,&blob,&error));
        check(device->CreateRootSignature(0,blob->GetBufferPointer(),blob->GetBufferSize(),IID_PPV_ARGS(&root)));
        D3D12_COMPUTE_PIPELINE_STATE_DESC pso={};pso.pRootSignature=root.Get();
        pso.CS={nr_prepare,sizeof nr_prepare};check(device->CreateComputePipelineState(&pso,IID_PPV_ARGS(&prepare)));
        pso.CS={nr_resolve,sizeof nr_resolve};check(device->CreateComputePipelineState(&pso,IID_PPV_ARGS(&resolve)));
    }
    void open(){
        wchar_t path[32768]={};DWORD n=sizeof path;
        if(RegGetValueW(HKEY_LOCAL_MACHINE,L"SOFTWARE\\NVIDIA Corporation\\Global\\NGXCore",L"FullPath",RRF_RT_REG_SZ,nullptr,path,&n))throw -13;
        auto flags=LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32;
        driver=LoadLibraryExW((fs::path(path)/L"_nvngx.dll").c_str(),nullptr,flags);
        if(!driver)throw -14;
        HMODULE me=nullptr;
        if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                reinterpret_cast<LPCWSTR>(&check),&me)||!GetModuleFileNameW(me,path,32768))throw -15;
        dir=fs::path(path).parent_path()/L"NR";
        if(!fs::is_regular_file(dir/L"nvngx_dlssnr.dll"))throw -16;
        plugin=LoadLibraryExW((dir/L"nvngx.dll_dlssnr.dll").c_str(),nullptr,flags);
        if(!plugin)throw -17;
        create=symbol<Create>(plugin,"dlssnr_call_create");
        evaluate=symbol<Evaluate>(plugin,"dlssnr_call_evaluate");
        release=symbol<Release>(plugin,"dlssnr_call_release");
        shutdown=symbol<Shutdown>(driver,"NVSDK_NGX_D3D12_Shutdown");
        destroy=symbol<Destroy>(driver,"NVSDK_NGX_D3D12_DestroyParameters");
        if(!GetEnvironmentVariableW(L"LOCALAPPDATA",path,32768))throw -18;
        cache=fs::path(path)/L"AndroidDesk"/L"NR";
        fs::create_directories(cache);
        int rc=symbol<Init>(driver,"NVSDK_NGX_D3D12_Init_Ext")(0x24480451ull,cache.c_str(),device.Get(),0x15,nullptr);
        if(rc!=1)throw rc;
        initialized=true;
        rc=symbol<Params>(driver,"NVSDK_NGX_D3D12_GetCapabilityParameters")(&parameters);
        if(rc!=1||!parameters)throw rc==1?-20:rc;
    }
    void begin(){
        check(allocator->Reset());check(cmd->Reset(allocator.Get(),nullptr));
    }
    void finish(){
        check(cmd->Close());ID3D12CommandList* batch[]={cmd.Get()};queue->ExecuteCommandLists(1,batch);
        check(queue->Signal(fence.Get(),++ticket));
        if(fence->GetCompletedValue()<ticket){
            check(fence->SetEventOnCompletion(ticket,completed));
            if(WaitForSingleObject(completed,15000)!=WAIT_OBJECT_0)throw -21;
        }
        check(device->GetDeviceRemovedReason());
    }
    ComPtr<ID3D12Resource> resource(DXGI_FORMAT format,UINT64 length,D3D12_HEAP_TYPE type,D3D12_RESOURCE_STATES state){
        ComPtr<ID3D12Resource> r;
        D3D12_HEAP_PROPERTIES memory={};memory.Type=type;memory.CreationNodeMask=memory.VisibleNodeMask=1;
        D3D12_RESOURCE_DESC desc={};
        const bool buffer=format==DXGI_FORMAT_UNKNOWN;
        desc.Dimension=buffer?D3D12_RESOURCE_DIMENSION_BUFFER:D3D12_RESOURCE_DIMENSION_TEXTURE2D;
        desc.Width=buffer?length:w;desc.Height=buffer?1:h;desc.DepthOrArraySize=desc.MipLevels=desc.SampleDesc.Count=1;
        desc.Format=format;desc.Layout=buffer?D3D12_TEXTURE_LAYOUT_ROW_MAJOR:D3D12_TEXTURE_LAYOUT_UNKNOWN;
        if(type==D3D12_HEAP_TYPE_DEFAULT)desc.Flags=D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS;
        check(device->CreateCommittedResource(&memory,D3D12_HEAP_FLAG_NONE,&desc,state,nullptr,IID_PPV_ARGS(&r)));
        return r;
    }
    void resize(unsigned width,unsigned height){
        if(feature){release(feature);feature=nullptr;}
        w=(width+15)&~15u;h=(height+15)&~15u;frames=0;
        color=resource(DXGI_FORMAT_R16G16B16A16_FLOAT,0,D3D12_HEAP_TYPE_DEFAULT,UAV);
        depth=resource(DXGI_FORMAT_R32_FLOAT,0,D3D12_HEAP_TYPE_DEFAULT,UAV);
        motion=resource(DXGI_FORMAT_R16G16_FLOAT,0,D3D12_HEAP_TYPE_DEFAULT,UAV);
        result=resource(DXGI_FORMAT_R16G16B16A16_FLOAT,0,D3D12_HEAP_TYPE_DEFAULT,UAV);
        upload=resource(DXGI_FORMAT_UNKNOWN,w*h*4,D3D12_HEAP_TYPE_UPLOAD,D3D12_RESOURCE_STATE_GENERIC_READ);
        packed=resource(DXGI_FORMAT_UNKNOWN,w*h*4,D3D12_HEAP_TYPE_DEFAULT,UAV);
        readback=resource(DXGI_FORMAT_UNKNOWN,w*h*4,D3D12_HEAP_TYPE_READBACK,D3D12_RESOURCE_STATE_COPY_DEST);
        auto handle=heap->GetCPUDescriptorHandleForHeapStart();
        for(auto r:{color.Get(),depth.Get(),motion.Get(),result.Get()}){
            device->CreateUnorderedAccessView(r,nullptr,nullptr,handle);
            handle.ptr+=device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV);
        }
        begin();
        feature=create((dir/L"nvngx_dlssnr.dll").c_str(),cache.c_str(),device.Get(),cmd.Get(),parameters,
                        w,h,0,1.0f,0,1.0f,1.0f,-1.0f,1,1);
        if(!feature){
            int *a=(int*)GetProcAddress(plugin,"dlssnr_call_last_init"),*b=(int*)GetProcAddress(plugin,"dlssnr_call_last_create");
            fprintf(stderr,"LinkDesk NR init=0x%x create=0x%x\n",a?*a:0,b?*b:0);
            throw -22;
        }
        finish();
    }
    void move(ID3D12Resource* r,D3D12_RESOURCE_STATES before,D3D12_RESOURCE_STATES after){
        D3D12_RESOURCE_BARRIER barrier={};
        barrier.Type=D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        barrier.Transition={r,D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,before,after};
        cmd->ResourceBarrier(1,&barrier);
    }
    void bind(ID3D12PipelineState *pso,UINT* args){
        ID3D12DescriptorHeap *tables[]={heap.Get()};
        cmd->SetDescriptorHeaps(1,tables);cmd->SetComputeRootSignature(root.Get());cmd->SetPipelineState(pso);
        cmd->SetComputeRoot32BitConstants(0,8,args,0);
        cmd->SetComputeRootShaderResourceView(1,upload->GetGPUVirtualAddress());
        cmd->SetComputeRootDescriptorTable(2,heap->GetGPUDescriptorHandleForHeapStart());
        cmd->SetComputeRootUnorderedAccessView(3,packed->GetGPUVirtualAddress());
        cmd->Dispatch((w+7)/8,(h+7)/8,1);
    }
    void draw(int width,int height,const BYTE* y,int yp,const BYTE* u,int up,const BYTE* v,int vp,
              int bt709,int full,BYTE* dest,int pitch,bool bgra,UINT strength){
        if(!feature||w!=((width+15)&~15u)||h!=((height+15)&~15u))resize(width,height);
        BYTE* mapped=nullptr;
        D3D12_RANGE empty={};
        check(upload->Map(0,&empty,(void**)&mapped));
        auto plane=[&](const BYTE* p,int stride,int cols,int rows){
            for(int i=0;i<rows;i++){memcpy(mapped,p,cols);mapped+=cols;p+=stride;}
        };
        plane(y,yp,bgra?width*4:width,height);
        if(!bgra){plane(u,up,width/2,height/2);plane(v,vp,width/2,height/2);}
        upload->Unmap(0,nullptr);
        UINT args[8]={(UINT)width,(UINT)height,(UINT)full,(UINT)bt709,w,h,bgra?1u:0u,strength};
        begin();bind(prepare.Get(),args);
        for(auto r:{color.Get(),depth.Get(),motion.Get()})move(r,UAV,READ);
        int rc=evaluate(cmd.Get(),feature,parameters,color.Get(),depth.Get(),motion.Get(),result.Get(),
                        w,h,w,h,0,frames==0,1.f,0,1.f,1.f,-1.f,1,1.f,1.f);
        if(rc!=1)throw rc;
        for(auto r:{color.Get(),depth.Get(),motion.Get()})move(r,READ,UAV);
        D3D12_RESOURCE_BARRIER sync={};sync.Type=D3D12_RESOURCE_BARRIER_TYPE_UAV;sync.UAV.pResource=result.Get();
        cmd->ResourceBarrier(1,&sync);
        bind(resolve.Get(),args);
        move(packed.Get(),UAV,D3D12_RESOURCE_STATE_COPY_SOURCE);
        cmd->CopyBufferRegion(readback.Get(),0,packed.Get(),0,width*height*4);
        move(packed.Get(),D3D12_RESOURCE_STATE_COPY_SOURCE,UAV);
        finish();
        D3D12_RANGE bytes={0,(SIZE_T)width*height*4};
        check(readback->Map(0,&bytes,(void**)&mapped));
        for(int row=0;row<height;row++)memcpy(dest+row*pitch,mapped+row*width*4,width*4);
        readback->Unmap(0,&empty);
        frames++;
    }
    ~Gpu(){
        if(feature&&release)release(feature);
        if(parameters&&destroy)destroy(parameters);
        // Retire all command lists and textures before closing the driver session.
        cmd.Reset();allocator.Reset();prepare.Reset();resolve.Reset();root.Reset();heap.Reset();
        upload.Reset();packed.Reset();readback.Reset();color.Reset();depth.Reset();motion.Reset();result.Reset();
        queue.Reset();fence.Reset();
        // One private NGX instance for the lifetime of this mirror process.
        // The driver-wide shutdown counterpart is paired with Init_Ext.
        if(initialized&&shutdown)shutdown();
        device.Reset();
        if(completed)CloseHandle(completed);
        if(plugin)FreeLibrary(plugin);
        if(driver)FreeLibrary(driver);
    }
};
std::mutex lockGpu;
Gpu* gpu=nullptr;
}
extern "C" __declspec(dllexport) int DeskNrFrame(int w,int h,const BYTE* y,int yp,const BYTE* u,int up,
    const BYTE* v,int vp,int bt709,int full,BYTE* dest,int pitch) {
    const bool bgra=bt709==2;
    if(!dest||!y||w<32||h<32||w>8192||h>8192||w*h>16777216||pitch<w*4||yp<(bgra?w*4:w)||
       (!bgra&&(!u||!v||up<w/2||vp<w/2||((w|h)&1))))return -1;
    std::lock_guard held(lockGpu);
    try {
        if(!gpu){
            auto tmp=std::make_unique<Gpu>();tmp->createDevice();tmp->open();gpu=tmp.release();
        }
        gpu->draw(w,h,y,yp,u,up,v,vp,bt709,full,dest,pitch,bgra,65);
        return 1;
    }catch(int rc){fprintf(stderr,"LinkDesk NR status=0x%x\n",rc);return rc==1?-23:rc;}
     catch(...){return -99;}
}
extern "C" __declspec(dllexport) void DeskNrStop(){
    std::lock_guard held(lockGpu);
    delete gpu;gpu=nullptr;
}
