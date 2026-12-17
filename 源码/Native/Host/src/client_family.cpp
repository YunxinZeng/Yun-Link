// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk extraction from src/client_family.cpp (see sources.json, NOTICE and tools/import_host.py)
#include "client_family.h"
namespace client_family {
  std::string_view
  to_string(family_e family) noexcept {
    switch (family) {
      case family_e::unknown:
        return unknown_id;
      case family_e::moonlight_vplus_android:
        return vplus_android_id;
      case family_e::moonlight_vplus_desktop:
        return vplus_desktop_id;
      case family_e::moonlight_macos_enhanced:
        return macos_enhanced_id;
      case family_e::voidlink:
        return voidlink_id;
      case family_e::moonlight_upstream:
        return upstream_id;
    }
    return unknown_id;
  }

  family_e
  family_from_string(std::string_view id) noexcept {
    if (id == vplus_android_id) {
      return family_e::moonlight_vplus_android;
    }
    if (id == vplus_desktop_id) {
      return family_e::moonlight_vplus_desktop;
    }
    if (id == macos_enhanced_id) {
      return family_e::moonlight_macos_enhanced;
    }
    if (id == voidlink_id) {
      return family_e::voidlink;
    }
    if (id == upstream_id) {
      return family_e::moonlight_upstream;
    }
    return family_e::unknown;
  }
}
