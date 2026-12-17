// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk extraction from src/platform/common.h (see sources.json, NOTICE and tools/import_host.py)
#pragma once
#include "../../../Foundation/src/platform/common.h"
namespace platf {
  enum class capture_e : int {
    ok,  ///< Success
    reinit,  ///< Need to reinitialize
    timeout,  ///< Timeout
    interrupted,  ///< Capture was interrupted
    error  ///< Error
  };
}
