// SPDX-License-Identifier: GPL-3.0-only
// Foundation source selection and bindings: tools/import_conversion.py
namespace platf::dxgi {
    bool desktop_update(const DXGI_OUTDUPL_FRAME_INFO& frame_info){
    const bool frame_update_flag = frame_info.LastPresentTime.QuadPart != 0;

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
          D3D11_TEXTURE2D_DESC t {};
          t.Width = width;
          t.Height = height;
          t.MipLevels = 1;
          t.ArraySize = 1;
          t.SampleDesc.Count = 1;
          t.Usage = D3D11_USAGE_STAGING;
          t.Format = capture_format;
          t.CPUAccessFlags = D3D11_CPU_ACCESS_READ;

          auto status = device->CreateTexture2D(&t, nullptr, &texture);

        if(FAILED(status))return -18;
        device_ctx->CopyResource(texture.get(), src);
      // Map the staging texture for CPU access (making it inaccessible for the GPU)
      status = device_ctx->Map(texture.get(), 0, D3D11_MAP_READ, 0, &img_info);

        if(FAILED(status))return -19;
        auto *y=static_cast<const uint8_t*>(img_info.pData);
        int lo=255,hi=0;
        for(UINT row=0;row<height;row+=8)
            for(UINT col=0;col<width;col+=8){
                int value=y[row*img_info.RowPitch+col];
                lo=std::min(lo,value);hi=std::max(hi,value);
            }
      device_ctx->Unmap(texture.get(), 0);

        return hi-lo;
    }
}
