// AndroidDesk MSVC diagnostic adapter. No global log file, network or service.
#pragma once
#include <windows.h>
#include <sstream>
#include <iomanip>
#include <string_view>
#include <algorithm>
#include <cassert>
#include <functional>
#include <memory>
#include <vector>
using namespace std::literals;
namespace desk {
    struct Diagnostic : std::ostringstream {
        ~Diagnostic() noexcept {
            try {OutputDebugStringA(("[AndroidDesk] "+str()+"\n").c_str());}catch(...){}
        }
    };
}
#define BOOST_LOG(level) ::desk::Diagnostic()
