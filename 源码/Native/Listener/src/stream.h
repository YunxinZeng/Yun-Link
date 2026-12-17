// SPDX-License-Identifier: GPL-3.0-only
// Foundation 92e8a850. AndroidDesk bindings in tools/import_media.py
#pragma once
#include "video.h"
#include "streaming/fec.h"
#include <mutex>
#include <optional>
#include <atomic>
namespace audio {
  struct config_t { int channels{},packetDuration{}; bool high_quality{},continuous{}; };
}
namespace stream {
  constexpr auto VIDEO_STREAM_PORT = 9;
  constexpr auto CONTROL_PORT = 10;
  constexpr auto AUDIO_STREAM_PORT = 11;
  constexpr auto MIC_STREAM_PORT = 12;  // Port for microphone streaming

  struct session_t;
  struct config_t {
    audio::config_t audio;
    video::config_t monitor;

    int packetsize;
    int minRequiredFecPackets;
    std::shared_ptr<video_fec::controller_t> fec_control;
    bool fec_feedback = false;
    bool video_ccfb = false;  ///< Negotiated RFC 8888 feedback on the encrypted control channel.
    bool endpoint_auto_refresh = false;
    int mlFeatureFlags;
    /// ds5::control_extension::mask_* directions the client offered in x-ml-general.ds5Extensions.
    std::uint32_t ds5ExtensionMask = 0;
    int controlProtocolType;
    int audioQosType;
    int videoQosType;

    uint32_t encryptionFlagsEnabled;

    std::optional<int> gcmap;
  };
  namespace session {
    enum class stop_reason_e : int {
      none,
      control_disconnect,
      control_timeout,
      protocol_error,
      video_ended,
      audio_ended,
      client_cancel,
      host_terminate,
    };

    const char *
    stop_reason_name(stop_reason_e reason);

    enum class state_e : int {
      STOPPED,  ///< The session is stopped
      STOPPING,  ///< The session is stopping
      STARTING,  ///< The session is starting
      RUNNING,  ///< The session is running
    };

    struct lifecycle_snapshot_t {
      state_e state;
      stop_reason_e stop_reason;
    };

    class lifecycle_t {
    public:
      explicit lifecycle_t(state_e initial_state = state_e::STOPPED) noexcept:
          _state(initial_state) {}

      state_e
      state() const noexcept {
        return _state.load(std::memory_order_acquire);
      }

      void
      set_state(state_e state) {
        std::lock_guard lock(_mutex);
        _state.store(state, std::memory_order_release);
      }

      bool
      request_stop(stop_reason_e reason) {
        std::lock_guard lock(_mutex);
        if (_state.load(std::memory_order_relaxed) != state_e::RUNNING) {
          return false;
        }

        _stop_reason = reason;
        _state.store(state_e::STOPPING, std::memory_order_release);
        return true;
      }

      lifecycle_snapshot_t
      snapshot() const {
        std::lock_guard lock(_mutex);
        return {
          _state.load(std::memory_order_relaxed),
          _stop_reason,
        };
      }

    private:
      mutable std::mutex _mutex;
      std::atomic<state_e> _state;
      stop_reason_e _stop_reason { stop_reason_e::none };
    };
  }  // namespace session
}
namespace desk {
  bool permit(const std::string&,bool);
  void end_stream();
  void poll_media(nlohmann::json&);
  bool play(uint32_t);
  bool started(uint32_t);
  int begin(rtsp_stream::launch_session_t&,stream::config_t&,const std::string&,const std::string&);
}
