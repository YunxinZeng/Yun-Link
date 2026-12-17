// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk extraction from src/platform/windows/display.h (see sources.json, NOTICE and tools/import_host.py)
#pragma once
#include "../common.h"
#include "../../utility.h"
#include "../../video.h"
#include <d3d11.h>
#include <dxgi1_5.h>
#include <chrono>
namespace platf::dxgi {
  // Add D3D11_CREATE_DEVICE_DEBUG here to enable the D3D11 debug runtime.
  // You should have a debugger like WinDbg attached to receive debug messages.
  auto constexpr D3D11_CREATE_DEVICE_FLAGS = 0;

  template <class T>
  void
  Release(T *dxgi) {
    dxgi->Release();
  }
  using factory1_t = util::safe_ptr<IDXGIFactory1, Release<IDXGIFactory1>>;
  using device_t = util::safe_ptr<ID3D11Device, Release<ID3D11Device>>;
  using device_ctx_t = util::safe_ptr<ID3D11DeviceContext, Release<ID3D11DeviceContext>>;
  using adapter_t = util::safe_ptr<IDXGIAdapter1, Release<IDXGIAdapter1>>;
  using output_t = util::safe_ptr<IDXGIOutput, Release<IDXGIOutput>>;
  using output1_t = util::safe_ptr<IDXGIOutput1, Release<IDXGIOutput1>>;
  using output5_t = util::safe_ptr<IDXGIOutput5, Release<IDXGIOutput5>>;
  using dup_t = util::safe_ptr<IDXGIOutputDuplication, Release<IDXGIOutputDuplication>>;
  using texture2d_t = util::safe_ptr<ID3D11Texture2D, Release<ID3D11Texture2D>>;
  using resource_t = util::safe_ptr<IDXGIResource, Release<IDXGIResource>>;

  struct display_base_t {
    factory1_t factory;
    adapter_t adapter;
    output_t output;
    device_t device;
    device_ctx_t device_ctx;
    DXGI_RATIONAL display_refresh_rate;
    int display_refresh_rate_rounded;
    DXGI_FORMAT capture_format;

    int init(const std::wstring &output_name);
    std::vector<DXGI_FORMAT> get_supported_capture_formats();
  };
  class duplication_t {
  public:
    dup_t dup;
    bool has_frame {};
    std::chrono::steady_clock::time_point last_protected_content_warning_time {};

    int
    init(display_base_t *display, const ::video::config_t &config);
    capture_e
    next_frame(DXGI_OUTDUPL_FRAME_INFO &frame_info, std::chrono::milliseconds timeout, resource_t::pointer *res_p);
    capture_e
    release_frame();

    ~duplication_t();
  };
}
