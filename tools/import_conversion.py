"""Foundation 92e8a8, SDR D3D11 NV12 compute branch, compiled into the listener."""
from pathlib import PurePosixPath
import re,hashlib

def extract(root, blobs, put):
    def source(path):
        b=(root/path).read_bytes()
        sha=hashlib.sha1(b'blob %d\0'%len(b)+b).hexdigest()
        if sha!=blobs[path]: raise ValueError(path)
        return b,sha
    shaders='src_assets/windows/assets/shaders/directx/'
    seen=set()
    def shader(name):
        if name in seen: return
        if '..' in PurePosixPath(name).parts or name.startswith('/'):raise ValueError(name)
        seen.add(name)
        b,h=source(shaders+name)
        put('shaders/'+name,b,shaders+name,h,False)
        for p in re.findall(r'^\s*#include\s+"([^"]+)"',b.decode(),re.M):
            shader(p)
    for kind in ('passthrough','linear'):
        shader(f'convert_yuv420_nv12_cs_{kind}.hlsl')
    paths=['src/video_colorspace.h','src/video_colorspace.cpp','src/platform/windows/display_vram.cpp','src/platform/windows/display_ram.cpp']
    def lines(i):
        b,h=source(paths[i])
        return lambda a,z:''.join(b.decode().splitlines(True)[a-1:z]),h
    header,h=lines(0)
    color,h2=lines(1)
    windows,h3=lines(2)
    notice='// SPDX-License-Identifier: GPL-3.0-only\n// Foundation source selection and bindings: tools/import_conversion.py\n'
    # SDR only, the caller rejects dynamic range/chroma modes not yet wired.
    put('src/colors.inl',(notice+'namespace video {\n'+header(65,71)+color(51,54)+
        '    constexpr bool synthetic_hdr_source=false;\n'+color(60,124)+color(180,317)).encode(),paths[:2],[h,h2],True)
    # Retain upstream CS dispatch and direct / scratch UAV paths. Input is a
    # borrowed, native-size desktop frame. No HDR analysis or scaling here.
    x=notice+'''#include "deskLinear.h"
#include "deskGamma.h"
namespace platf::dxgi {
    using buf_t=util::safe_ptr<ID3D11Buffer,Release<ID3D11Buffer>>;
    using uav_t=util::safe_ptr<ID3D11UnorderedAccessView,Release<ID3D11UnorderedAccessView>>;
    using srv_t=util::safe_ptr<ID3D11ShaderResourceView,Release<ID3D11ShaderResourceView>>;
    using cs_t=util::safe_ptr<ID3D11ComputeShader,Release<ID3D11ComputeShader>>;
'''+windows(144,161)+windows(163,167)+'''
    // The capture owns a fixed encoder surface and colorspace until stream teardown.
    // Retain the Foundation conversion resources for that lifetime, never the DXGI input.
    struct native_conversion {
      cs_t shader;
      uav_t cs_y_uav,cs_uv_uav;
      buf_t color_matrix,cs_layout_cbuf;
      texture2d_t cs_scratch_tex;
      bool cs_writes_output_directly=false;
      int cs_dispatch_groups_x{},cs_dispatch_groups_y{};
      ID3D11Texture2D *target=nullptr;
      DXGI_FORMAT source_format=DXGI_FORMAT_UNKNOWN;
    bool convert_native(display_base_t& display,ID3D11Texture2D *src,ID3D11Texture2D *dst,
                        const video::sunshine_colorspace_t& colorspace){
      auto& device=display.device;
      auto& device_ctx=display.device_ctx;
      D3D11_TEXTURE2D_DESC input{},output{};
      src->GetDesc(&input);
      dst->GetDesc(&output);
      if(input.Width!=output.Width || input.Height!=output.Height || output.Format!=DXGI_FORMAT_NV12) return false;
      const bool linear=input.Format==DXGI_FORMAT_R16G16B16A16_FLOAT;
      if(!linear && input.Format!=DXGI_FORMAT_B8G8R8A8_UNORM && input.Format!=DXGI_FORMAT_B8G8R8X8_UNORM &&
         input.Format!=DXGI_FORMAT_R8G8B8A8_UNORM) return false;
      srv_t view;
      if(FAILED(device->CreateShaderResourceView(src,nullptr,&view)))return false;
      auto input_srv=view.get();
      constexpr bool write_hdr_analysis_snapshot=false;
      uav_t hdr_analysis_snapshot_uav,hdr_global_histogram_uav;
      buf_t hdr_analysis_snapshot_cbuf,hdr_encoding_cbuf;
      const int cs_copy_w=output.Width,cs_copy_h=output.Height;
      if(target && (target!=dst || source_format!=input.Format)) *this=native_conversion{};
      if(!target){
      if(FAILED(device->CreateComputeShader(linear?deskLinear:deskGamma,
          linear?sizeof(deskLinear):sizeof(deskGamma),nullptr,&shader)))return false;
      const int active_w=output.Width,active_h=output.Height,active_offset_x=0,active_offset_y=0;
      const int input_width=input.Width,input_height=input.Height,out_width=active_w,out_height=active_h;
      const auto format=output.Format;
      constexpr bool is_p010=false;
      const auto color_vectors=video::color_vectors_from_colorspace(colorspace,true);
      if(!color_vectors)return false;
      color_matrix=make_buffer(device.get(), *color_vectors);
      if(!color_matrix)return false;
'''+windows(3038,3039)+windows(3059,3080)+windows(3083,3093)+'''
        if(FAILED(status))return false;
'''+windows(3101,3101)+'''
        if(FAILED(status))return false;
'''+windows(3109,3109)+'''
        if(FAILED(status))return false;
      }
'''+windows(3195,3206)+'''
      if(!cs_layout_cbuf)return false;
'''+windows(3287,3288)+'''      source_format=input.Format;
      target=dst;
      }
'''+windows(3346,3348)+windows(3353,3354)+windows(3357,3373)+windows(3379,3379)+windows(3385,3396)+windows(3405,3409)+windows(3413,3414)+'    };\n}\n'
    x=x.replace('output_texture.get()', 'dst').replace('if (output_texture)', 'if (output.BindFlags & D3D11_BIND_UNORDERED_ACCESS)')
    put('src/convert.inl',x.encode(),paths[2],h3,True)

    ram,h4=lines(3)
    # Luma variation diagnostic on the single local preview. No raw frame escapes.
    x=notice+'''namespace platf::dxgi {
    bool desktop_update(const DXGI_OUTDUPL_FRAME_INFO& frame_info){
'''+windows(3961,3961)+'''
        return frame_update_flag;
    }
    int verify_luma(display_base_t& display, ID3D11Texture2D* src) {
        auto &device=display.device;
        auto &device_ctx=display.device_ctx;
        D3D11_TEXTURE2D_DESC desc{};
        src->GetDesc(&desc);
        const auto width=desc.Width,height=desc.Height;
        auto capture_format=desc.Format;
        texture2d_t texture;
        D3D11_MAPPED_SUBRESOURCE img_info{};
'''+ram(236,246)+'''
        if(FAILED(status))return -18;
'''+ram(269,269).replace('src.get()','src')+ram(287,288)+'''
        if(FAILED(status))return -19;
        auto *y=static_cast<const uint8_t*>(img_info.pData);
        int lo=255,hi=0;
        for(UINT row=0;row<height;row+=8)
            for(UINT col=0;col<width;col+=8){
                int value=y[row*img_info.RowPitch+col];
                lo=std::min(lo,value);hi=std::max(hi,value);
            }
'''+ram(305,305)+'''
        return hi-lo;
    }
}
'''
    put('src/verify_luma.inl',x.encode(),paths[2:],[h3,h4],True)
