// SPDX-License-Identifier: GPL-3.0-only
#pragma once
#include "src/nvhttp/pairing.h"
#include <filesystem>
#include <mutex>
#include "ShardCheck.h"
// Never forward upstream log arguments (addresses, names or PIN requests) to WPF.
struct DiscardLog { template<class T> DiscardLog& operator<<(T const&){return *this;} };
#define BOOST_LOG(lvl) DiscardLog{}
namespace http { inline std::string unique_id; }
namespace video {struct config_t;}
namespace desk {
  inline unsigned codec_mask{};
  unsigned probe() noexcept;
  int configure(const video::config_t&,ShardCheck*) noexcept;
  void arm(bool) noexcept;
  bool publish(bool);
  inline std::filesystem::path state_file;
  inline constexpr int port=48989;
  inline std::string name="AndroidDesk";
  struct App { int id; std::string name; };
  inline const std::vector<App> library{{1,"Desktop"}};
  inline std::mutex metrics_mutex;
  inline nlohmann::json metrics;
  inline void observe(nlohmann::json event){std::lock_guard lock(metrics_mutex);metrics=std::move(event);}
  void list(nvhttp::pairing::resp_https_t,nvhttp::pairing::req_https_t);
}
namespace nvhttp {
  void reset_requests();
  void routes(web::Server<web::HTTP>&, web::Server<SunshineHTTPS>&);
}
