// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk excerpt, see sources.json and NOTICE
#pragma once
#include <array>
#include <string>
#include <utility>
namespace platf {
  enum class pix_fmt_e {
    yuv420p,  ///< YUV 4:2:0
    yuv420p10,  ///< YUV 4:2:0 10-bit
    nv12,  ///< NV12
    p010,  ///< P010
    ayuv,  ///< AYUV
    yuv444p16,  ///< Planar 10-bit (shifted to 16-bit) YUV 4:4:4
    y410,  ///< Y410
    unknown  ///< Unknown
  };
  struct hdr_frame_luminance_stats_t {
    /// Number of maxRGB percentiles HDR10+ deployment profiles carry.
    /// Kept in sync with video::hdr_metadata::hdr10plus_percentages by a static_assert there.
    static constexpr size_t HDR10PLUS_PERCENTILES = 9;

    float min_maxrgb = 0.0f;  ///< Minimum of max(R,G,B) across all pixels (nits)
    float max_maxrgb = 0.0f;  ///< Maximum of max(R,G,B) across all pixels (nits)
    float avg_maxrgb = 0.0f;  ///< Arithmetic mean of max(R,G,B) in linear light (nits), for HDR10+
    /// Arithmetic mean of the PQ-coded max(R,G,B), in normalized PQ signal space, for
    /// HDR Vivid. Accumulated per pixel by the analyzer, like avg_maxrgb, and
    /// deliberately derived from neither its result nor the histogram: PQ is concave,
    /// so PQ(mean(nits)) sits far above mean(PQ(nits)) on a dark frame with highlights,
    /// and the histogram is point-sampled per analysis cell. Zero alongside a nonzero
    /// avg_maxrgb means the analyzer did not produce one, which HDR Vivid rejects.
    float avg_maxrgb_pq = 0.0f;
    /// First percentile and near-black coverage from the analyzer's PQ histogram.
    /// `near_black_fraction` is the fraction in histogram bin zero (PQ < 1/256).
    /// The validity bit distinguishes an older analyzer from a genuinely black frame.
    float percentile_1_pq = 0.0f;
    float near_black_fraction = 0.0f;
    bool near_black_stats_valid = false;
    float percentile_10_pq = 0.0f;  ///< 10th percentile in normalized PQ signal space
    float percentile_90_pq = 0.0f;  ///< 90th percentile in normalized PQ signal space
    /// 99th percentile of maxRGB (nits). Reported as the HDR10+ maxSCL; see
    /// video::hdr_metadata::hdr10plus_from_luminance() for why it is not max_maxrgb.
    float percentile_99 = 0.0f;
    /// maxRGB (nits) at each HDR10+ percentage, ordered like hdr10plus_percentages.
    float distribution_maxrgb[HDR10PLUS_PERCENTILES] = {};
    float analysis_max_nits = 0.0f;  ///< Upper luminance bound used by the analyzer
    uint64_t sample_sequence = 0;  ///< Increments only when a new GPU readback completes
    bool valid = false;  ///< Whether stats are available (false on first frame)
  };
}
