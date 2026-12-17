// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk extraction from src/rtsp.h (see sources.json, NOTICE and tools/import_host.py)
#pragma once
#include "crypto.h"
namespace rtsp_stream {
  struct launch_session_t {
    uint32_t id;
    std::string client_cert_uuid;
    std::string rtsp_peer_address;
    std::string unique_id;
    std::optional<crypto::cipher::gcm_t> rtsp_cipher;
  };
}
