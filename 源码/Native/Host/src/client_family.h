// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk extraction from src/client_family.h (see sources.json, NOTICE and tools/import_host.py)
#pragma once
#include <cstdint>
#include <map>
#include <optional>
#include <string>
#include <string_view>
namespace client_family {
  inline constexpr std::string_view unknown_id = "unknown";
  inline constexpr std::string_view vplus_android_id = "moonlight-vplus-android";
  inline constexpr std::string_view vplus_desktop_id = "moonlight-vplus-desktop";
  inline constexpr std::string_view macos_enhanced_id = "moonlight-macos-enhanced";
  inline constexpr std::string_view voidlink_id = "voidlink";
  inline constexpr std::string_view upstream_id = "moonlight-upstream";

  enum class family_e : std::uint8_t {
    unknown,
    moonlight_vplus_android,
    moonlight_vplus_desktop,
    moonlight_macos_enhanced,
    voidlink,
    moonlight_upstream,
  };

  std::string_view
  to_string(family_e family) noexcept;
  family_e
  family_from_string(std::string_view id) noexcept;
  struct record_t {
    family_e family { family_e::unknown };
    std::string version;
    std::string os;
    std::string source;
    std::int64_t last_seen {};
    std::uint8_t rank {};
  };
}
