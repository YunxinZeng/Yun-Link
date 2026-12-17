// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk excerpt, see sources.json and NOTICE
#pragma once
#include <array>
#include <string>
#include <utility>
namespace video {
  enum class colorspace_e {
    rec601,  ///< Rec. 601
    rec709,  ///< Rec. 709
    bt2020sdr,  ///< Rec. 2020 SDR
    bt2020,  ///< Rec. 2020 HDR with PQ (ST 2084)
    bt2020hlg,  ///< Rec. 2020 HDR with HLG (ARIB STD-B67)
  };

  struct sunshine_colorspace_t {
    colorspace_e colorspace;
    bool full_range;
    unsigned bit_depth;
  };
}

namespace video {
  inline bool
  colorspace_is_hdr(const sunshine_colorspace_t &colorspace) {
    return colorspace.colorspace == colorspace_e::bt2020 ||
           colorspace.colorspace == colorspace_e::bt2020hlg;
  }

  inline bool
  colorspace_is_hlg(const sunshine_colorspace_t &colorspace) {
    return colorspace.colorspace == colorspace_e::bt2020hlg;
  }

  inline bool
  colorspace_is_pq(const sunshine_colorspace_t &colorspace) {
    return colorspace.colorspace == colorspace_e::bt2020;
  }
}
