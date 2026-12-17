// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk extraction from src/video.h (see sources.json, NOTICE and tools/import_host.py)
#pragma once
#include <memory>
#include "streaming/bitrate.h"
namespace video {
  struct config_t {
    int width;  // Video width in pixels
    int height;  // Video height in pixels
    int framerate;  // Requested framerate, used in individual frame bitrate budget calculation
    int bitrate;  // Video bitrate in kilobits (1000 bits) for requested framerate
    int slicesPerFrame;  // Number of slices per frame
    int numRefFrames;  // Max number of reference frames

    /* Requested color range and SDR encoding colorspace, HDR encoding colorspace is always BT.2020+ST2084
       Color range (encoderCscMode & 0x1) : 0 - limited, 1 - full
       SDR encoding colorspace (encoderCscMode >> 1) : 0 - BT.601, 1 - BT.709, 2 - BT.2020 */
    int encoderCscMode;

    int videoFormat;  // 0 - H.264, 1 - HEVC, 2 - AV1

    /* Encoding color depth and HDR transfer function:
       0 - SDR 8-bit
       1 - HDR 10-bit with PQ (SMPTE ST 2084)
       2 - HDR 10-bit with HLG (ARIB STD-B67)
       HDR encoding activates when dynamicRange > 0 and the display is operating in HDR mode */
    int dynamicRange;

    /* Selected dynamic HDR format for this session, as hdr::dynamic_hdr_format_e
       (0 none, 1 HDR10+, 2 vivid PQ, 3 vivid HLG, 4 Dolby Vision Profile 8.1).
       Negotiated once in the RTSP ANNOUNCE from the client's reported capabilities;
       the encode path gates Dolby Vision RPU injection on it. */
    int dynamic_hdr_format = 0;

    int chromaSamplingType;  // 0 - 4:2:0, 1 - 4:4:4

    int enableIntraRefresh;  // 0 - disabled, 1 - enabled

    // NTSC framerate support: use frameRateNum/frameRateDen for precise framerate
    // e.g., 120000/1001 = 119.88fps (NTSC), 60000/1001 = 59.94fps
    // When frameRateDen is 0 or 1, use integer framerate
    int frameRateNum = 0;  // Framerate numerator (0 = use integer framerate)
    int frameRateDen = 1;  // Framerate denominator
    std::shared_ptr<streaming::bitrate_budget_t> bitrate_budget;
    std::uint32_t dynamic_hdr_additional_payloads = 0;
    // Helper to get effective framerate as double
    double get_effective_framerate() const {
      if (frameRateNum > 0 && frameRateDen > 0) {
        return static_cast<double>(frameRateNum) / frameRateDen;
      }
      return static_cast<double>(framerate);
    }
  };
}
