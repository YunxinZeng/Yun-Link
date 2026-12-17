// SPDX-License-Identifier: GPL-3.0-only
// Foundation and moonlight-common-c excerpts. See tools/import_shards.py.
#include "DeskBinding.h"
#include "src/rtsp.h"
#include "src/stream.h"
// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk extraction from src/rtsp.cpp (see sources.json, NOTICE and tools/import_host.py)
#include "utility.h"
#include "streaming/client_framerate.h"
#include "video.h"
#include "streaming/fec.h"
#include "moonlight-common-c/src/PyrowaveProtocol.h"
extern "C" {
#include "moonlight-common-c/src/Rtsp.h"
}
#include <charconv>
#include <unordered_map>
namespace rtsp_stream {
  using namespace std::literals;
  bool announce_video_request(PRTSP_MESSAGE req, video::config_t &monitor, int &configuredBitrateKbps,
                              int &maximumBitrateKbps, unsigned host_fec, bool host_automatic,
                              unsigned auto_max, int ceiling,int &packetsize,int &minRequiredFecPackets, stream::config_t& config) {
    const std::string_view payload(req->payload, size_t(req->payloadLength));
    std::vector<std::string_view> lines;

    auto whitespace = [](char ch) {
      return ch == '\n' || ch == '\r';
    };

    {
      auto pos = std::begin(payload);
      auto begin = pos;
      while (pos != std::end(payload)) {
        if (whitespace(*pos++)) {
          lines.emplace_back(std::to_address(begin), pos - begin - 1);

          while (pos != std::end(payload) && whitespace(*pos)) {
            ++pos;
          }
          begin = pos;
        }
      }
      if (begin != std::end(payload)) lines.emplace_back(std::to_address(begin), std::end(payload) - begin);
    }

    std::string_view client;
    std::unordered_map<std::string_view, std::string_view> args;

    for (auto line : lines) {
      auto type = line.substr(0, 2);
      if (type == "s="sv) {
        client = line.substr(2);
      }
      else if (type == "a=") {
        auto pos = line.find(':');
        if (pos == std::string_view::npos || pos < 3) {
          return false;
        }

        auto name = line.substr(2, pos - 2);
        auto val = line.substr(pos + 1);

        if (!val.empty() && val.back() == ' ') {
          val = val.substr(0, val.size() - 1);
        }
        if ((name == "x-ml-general.endpointAutoRefreshVersion"sv || name == "x-ml-video.usbStreamVersion"sv) && args.contains(name)) {
          return false;
        }
        auto [entry, inserted] = args.emplace(name, val);
        if (!inserted && (name == "x-ml-audio.codec" || name.starts_with("x-ml-audio.mat-"))) {
          return false;
        }
      }
    }
    // Initialize any omitted parameters to defaults
    args.try_emplace("x-nv-video[0].encoderCscMode"sv, "0"sv);
    args.try_emplace("x-nv-vqos[0].bitStreamFormat"sv, "0"sv);
    args.try_emplace("x-nv-video[0].dynamicRangeMode"sv, "0"sv);
    args.try_emplace("x-nv-aqos.packetDuration"sv, "5"sv);
    args.try_emplace("x-nv-general.useReliableUdp"sv, "1"sv);
    args.try_emplace("x-nv-vqos[0].fec.minRequiredFecPackets"sv, "0"sv);
    args.try_emplace("x-nv-general.featureFlags"sv, "135"sv);
    args.try_emplace("x-ml-general.featureFlags"sv, "0"sv);
    args.try_emplace("x-nv-vqos[0].qosTrafficType"sv, "5"sv);
    args.try_emplace("x-nv-aqos.qosTrafficType"sv, "4"sv);
    args.try_emplace("x-ml-video.configuredBitrateKbps"sv, "0"sv);
    args.try_emplace("x-ss-general.encryptionEnabled"sv, "0"sv);
    args.try_emplace("x-ss-video[0].chromaSamplingType"sv, "0"sv);
    args.try_emplace("x-ss-video[0].intraRefresh"sv, "0"sv);
    args.try_emplace("x-nv-video[0].clientRefreshRateX100"sv, "0"sv);  // NTSC framerate support (e.g., 5994 = 59.94fps)
    int client_fec = video_fec::host_preference;
    auto getArg = [&args](std::string_view key) {
      const auto value = args.at(key);
      int checked;
      auto parsed = std::from_chars(value.data(), value.data()+value.size(), checked);
      if (value.empty() || value.size() > 11 || parsed.ec != std::errc{} ||
          parsed.ptr != value.data()+value.size()) throw std::invalid_argument("SDP integer");
      return util::from_view(value);
    };
      packetsize = getArg("x-nv-video[0].packetSize"sv);
      minRequiredFecPackets = getArg("x-nv-vqos[0].fec.minRequiredFecPackets"sv);
      const int channels = getArg("x-nv-audio.surround.numChannels"sv);
      bool high_quality = getArg("x-nv-audio.surround.AudioQuality"sv);
      const int controlProtocolType = getArg("x-nv-general.useReliableUdp"sv);
      config.audio.packetDuration = getArg("x-nv-aqos.packetDuration"sv);
      config.controlProtocolType = getArg("x-nv-general.useReliableUdp"sv);
      config.mlFeatureFlags = getArg("x-ml-general.featureFlags"sv);
      config.encryptionFlagsEnabled = getArg("x-ss-general.encryptionEnabled"sv);
      const auto fec_summary = args.find("x-ml-video.fecSummaryVersion"sv);
      const bool fec_feedback = fec_summary != args.end() && fec_summary->second == "1" && controlProtocolType == 13;
      if (const auto requested = args.find("x-ml-video.fecPercentage"sv); requested != args.end()) {
        const auto value = video_fec::parse_preference(requested->second);
        if (!value || !fec_feedback) {
          return false;
        }
        client_fec = *value;
      }
      monitor.height = getArg("x-nv-video[0].clientViewportHt"sv);
      monitor.width = getArg("x-nv-video[0].clientViewportWd"sv);
      monitor.framerate = getArg("x-nv-video[0].maxFPS"sv);
      if (const auto usable = streaming::usable_client_framerate(monitor.framerate); usable != monitor.framerate) {
        // the capture pacing divides by this rate: a client that announces 0 would crash the host at its first frame
        monitor.framerate = usable;
      }
      monitor.bitrate = getArg("x-nv-vqos[0].bw.maximumBitrateKbps"sv);
      monitor.slicesPerFrame = getArg("x-nv-video[0].videoEncoderSlicesPerFrame"sv);
      monitor.numRefFrames = getArg("x-nv-video[0].maxNumReferenceFrames"sv);
      monitor.encoderCscMode = getArg("x-nv-video[0].encoderCscMode"sv);
      monitor.videoFormat = getArg("x-nv-vqos[0].bitStreamFormat"sv);
      monitor.dynamicRange = getArg("x-nv-video[0].dynamicRangeMode"sv);
      monitor.chromaSamplingType = getArg("x-ss-video[0].chromaSamplingType"sv);
      monitor.enableIntraRefresh = getArg("x-ss-video[0].intraRefresh"sv);
      int clientRefreshRateX100 = getArg("x-nv-video[0].clientRefreshRateX100"sv);

      // The fractional refresh (the client's display rate times 100) may only refine the effective rate,
      // never exceed it: the fallback and the cap that replaced an unusable maxFPS bind this path too,
      // or capture pacing and the encoder would run above the rate the announcement allows.
      const auto frame_rate = streaming::effective_frame_rate(clientRefreshRateX100, monitor.framerate);
      monitor.frameRateNum = frame_rate.num;
      monitor.frameRateDen = frame_rate.den;
      configuredBitrateKbps = getArg("x-ml-video.configuredBitrateKbps"sv);
    if (channels == 2) {
      for (auto option = req->options; option != nullptr; option = option->next) {
        if ("Host"sv == option->option) {
          std::string_view content { option->content };
          high_quality = (content.find("0.0.0.0"sv) == std::string::npos);
        }
      }
    }
    if (channels < 1 || channels > 12 || monitor.bitrate < 0 || configuredBitrateKbps < 0) return false;
    config.audio.channels=channels;config.audio.high_quality=high_quality;
    maximumBitrateKbps = monitor.bitrate;
    const bool legacy_rs = monitor.videoFormat != LI_PYROWAVE_VIDEO_FORMAT;
    if (legacy_rs) {
      auto fec_control = std::make_shared<video_fec::controller_t>();
      config.fec_control=fec_control;
      fec_control->initialize(host_fec, host_automatic, auto_max);
      if (client_fec >= video_fec::automatic_preference) {
        fec_control->set_mode(client_fec == video_fec::automatic_preference ?
                                       video_fec::mode_e::automatic :
                                       video_fec::mode_e::fixed,
          std::max(0, client_fec));
      }
    }
    const unsigned initial_fec = !legacy_rs      ? 0 :
                                 client_fec >= 0 ? client_fec :
                                                   host_fec;
    const bool automatic_fec = legacy_rs && client_fec < 0 &&
                               (client_fec == video_fec::automatic_preference || host_automatic);
    const bool has_total_request = configuredBitrateKbps > 0;
    const auto total_request = has_total_request ? configuredBitrateKbps :
                                                   streaming::total_bitrate(monitor.bitrate, initial_fec);
    const auto audio_reserve = has_total_request ?
                                 (high_quality ? 256 : 96) * channels :
                                 0;
    monitor.bitrate_budget = std::make_shared<streaming::bitrate_budget_t>(
      static_cast<int>(std::min<std::int64_t>(total_request, std::numeric_limits<int>::max())),
      ceiling, audio_reserve, has_total_request ? 500 : 0,
      initial_fec, automatic_fec);
    monitor.bitrate = monitor.bitrate_budget->applied().encoder_kbps;
    return true;
  }
}
