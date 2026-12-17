// SPDX-License-Identifier: GPL-3.0-only
// Foundation source selection and bindings: tools/import_conversion.py
#include "deskLinear.h"
#include "deskGamma.h"
namespace platf::dxgi {
    using buf_t=util::safe_ptr<ID3D11Buffer,Release<ID3D11Buffer>>;
    using uav_t=util::safe_ptr<ID3D11UnorderedAccessView,Release<ID3D11UnorderedAccessView>>;
    using srv_t=util::safe_ptr<ID3D11ShaderResourceView,Release<ID3D11ShaderResourceView>>;
    using cs_t=util::safe_ptr<ID3D11ComputeShader,Release<ID3D11ComputeShader>>;
  template <class T>
  buf_t
  make_buffer(device_t::pointer device, const T &t) {
    static_assert(sizeof(T) % 16 == 0, "Buffer needs to be aligned on a 16-byte alignment");

    D3D11_BUFFER_DESC buffer_desc {
      sizeof(T),
      D3D11_USAGE_IMMUTABLE,
      D3D11_BIND_CONSTANT_BUFFER
    };

    D3D11_SUBRESOURCE_DATA init_data {
      &t
    };

    buf_t::pointer buf_p;
    auto status = device->CreateBuffer(&buffer_desc, &init_data, &buf_p);
    if (status) {
      return nullptr;
    }

    return buf_t { buf_p };
  }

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
      const DXGI_FORMAT y_fmt = is_p010 ? DXGI_FORMAT_R16_UNORM : DXGI_FORMAT_R8_UNORM;
      const DXGI_FORMAT uv_fmt = is_p010 ? DXGI_FORMAT_R16G16_UNORM : DXGI_FORMAT_R8G8_UNORM;
      D3D11_UNORDERED_ACCESS_VIEW_DESC y_uav_desc = {};
      y_uav_desc.Format = y_fmt;
      y_uav_desc.ViewDimension = D3D11_UAV_DIMENSION_TEXTURE2D;

      D3D11_UNORDERED_ACCESS_VIEW_DESC uv_uav_desc = {};
      uv_uav_desc.Format = uv_fmt;
      uv_uav_desc.ViewDimension = D3D11_UAV_DIMENSION_TEXTURE2D;

      bool direct_ok = false;
      if (output.BindFlags & D3D11_BIND_UNORDERED_ACCESS) {
        uav_t y_uav_try, uv_uav_try;
        auto s1 = device->CreateUnorderedAccessView(dst, &y_uav_desc, &y_uav_try);
        auto s2 = SUCCEEDED(s1)
                    ? device->CreateUnorderedAccessView(dst, &uv_uav_desc, &uv_uav_try)
                    : s1;
        if (SUCCEEDED(s1) && SUCCEEDED(s2)) {
          cs_y_uav = std::move(y_uav_try);
          cs_uv_uav = std::move(uv_uav_try);
          cs_writes_output_directly = true;
          direct_ok = true;
        }
      }
      if (!direct_ok) {
        D3D11_TEXTURE2D_DESC scratch_desc = {};
        scratch_desc.Width = out_width;
        scratch_desc.Height = out_height;
        scratch_desc.MipLevels = 1;
        scratch_desc.ArraySize = 1;
        scratch_desc.SampleDesc.Count = 1;
        scratch_desc.Format = format;
        scratch_desc.Usage = D3D11_USAGE_DEFAULT;
        scratch_desc.BindFlags = D3D11_BIND_UNORDERED_ACCESS;
        auto status = device->CreateTexture2D(&scratch_desc, nullptr, &cs_scratch_tex);

        if(FAILED(status))return false;
        status = device->CreateUnorderedAccessView(cs_scratch_tex.get(), &y_uav_desc, &cs_y_uav);

        if(FAILED(status))return false;
        status = device->CreateUnorderedAccessView(cs_scratch_tex.get(), &uv_uav_desc, &cs_uv_uav);

        if(FAILED(status))return false;
      }
      struct LayoutCB {
        int32_t out_rect_offset[2];
        int32_t out_rect_size[2];
        int32_t src_size[2];
        int32_t pad[2];
      } layout = {
        { active_offset_x, active_offset_y },
        { active_w, active_h },
        { input_width, input_height },
        { 0, 0 },
      };
      cs_layout_cbuf = make_buffer(device.get(), layout);

      if(!cs_layout_cbuf)return false;
      cs_dispatch_groups_x = (active_w + 15) / 16;
      cs_dispatch_groups_y = (active_h + 15) / 16;
      source_format=input.Format;
      target=dst;
      }
      // Unbind PS-side render targets to avoid SRV/RTV hazards.
      ID3D11RenderTargetView *null_rtv[2] = { nullptr, nullptr };
      device_ctx->OMSetRenderTargets(2, null_rtv, nullptr);
      device_ctx->CSSetShader(shader.get(), nullptr, 0);
      device_ctx->CSSetShaderResources(0, 1, &input_srv);
      ID3D11UnorderedAccessView *uavs[4] = {
        cs_y_uav.get(),
        cs_uv_uav.get(),
        write_hdr_analysis_snapshot ? hdr_analysis_snapshot_uav.get() : nullptr,
        write_hdr_analysis_snapshot ? hdr_global_histogram_uav.get() : nullptr,
      };
      const UINT uav_count = write_hdr_analysis_snapshot ? 4 : 2;
      device_ctx->CSSetUnorderedAccessViews(0, uav_count, uavs, nullptr);
      ID3D11Buffer *cbufs[3] = {
        color_matrix.get(),
        cs_layout_cbuf.get(),
        write_hdr_analysis_snapshot ? hdr_analysis_snapshot_cbuf.get() : nullptr,
      };
      const UINT cbuf_count = write_hdr_analysis_snapshot ? 3 : 2;
      device_ctx->CSSetConstantBuffers(0, cbuf_count, cbufs);
      ID3D11Buffer *hdr_params = hdr_encoding_cbuf.get();
      device_ctx->CSSetConstantBuffers(3, 1, &hdr_params);
        device_ctx->Dispatch((UINT) cs_dispatch_groups_x, (UINT) cs_dispatch_groups_y, 1);
      // Unbind CS resources to release the UAVs before any subsequent ops.
      ID3D11ShaderResourceView *null_srv = nullptr;
      ID3D11UnorderedAccessView *null_uavs[4] = { nullptr, nullptr, nullptr, nullptr };
      ID3D11SamplerState *null_samp = nullptr;
      device_ctx->CSSetShaderResources(0, 1, &null_srv);
      device_ctx->CSSetSamplers(0, 1, &null_samp);
      device_ctx->CSSetUnorderedAccessViews(0, uav_count, null_uavs, nullptr);
      ID3D11Buffer *null_cb[3] = { nullptr, nullptr, nullptr };
      device_ctx->CSSetConstantBuffers(0, cbuf_count, null_cb);
      ID3D11Buffer *null_hdr_params = nullptr;
      device_ctx->CSSetConstantBuffers(3, 1, &null_hdr_params);
      device_ctx->CSSetShader(nullptr, nullptr, 0);
      if (!cs_writes_output_directly) {
        D3D11_BOX src_box = { 0, 0, 0, (UINT) cs_copy_w, (UINT) cs_copy_h, 1 };
        device_ctx->CopySubresourceRegion(dst, 0, 0, 0, 0,
                                          cs_scratch_tex.get(), 0, &src_box);
      }
      return true;
    }
    };
}
