// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk LAN integration. Adaptations recorded in tools/import_listener.py.
#pragma once
#include "launch_session_manager.h"
#include <optional>
namespace rtsp_stream {
  constexpr auto RTSP_SETUP_PORT = 21;
  struct launch_session_t {
    uint32_t id;

    crypto::aes_t gcm_key;
    crypto::aes_t iv;

    std::string av_ping_payload;
    uint32_t control_connect_data;
    std::string client_cert_uuid;
    std::string rtsp_peer_address;
    bool host_audio;
    std::string unique_id;
    std::string client_name;
    int width;
    int height;
    int fps;
    int gcmap;
    int appid;
    int surround_info;
    std::string surround_params;
    bool continuous_audio;
    bool enable_hdr;
    bool enable_sops;
    bool enable_mic { false };
    std::chrono::steady_clock::time_point created { std::chrono::steady_clock::now() };
    std::chrono::steady_clock::time_point last_rtsp_step { std::chrono::steady_clock::now() };
    std::optional<crypto::cipher::gcm_t> rtsp_cipher;
    std::string rtsp_url_scheme;
    uint32_t rtsp_iv_counter;
    bool setup_video { false };
    bool setup_audio { false };
    bool setup_control { false };
    bool setup_mic { false };

    bool stream_session_started{};
    std::string stream_announce_payload;
  };
  bool listen(const std::string&);
  void shutdown();
  launch_ticket_register_e launch_session_raise(std::shared_ptr<launch_session_t>);
}
