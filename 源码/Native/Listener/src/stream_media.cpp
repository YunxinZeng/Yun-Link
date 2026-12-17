// SPDX-License-Identifier: GPL-3.0-only
// Foundation 92e8a850. AndroidDesk bindings in tools/import_media.py
#include <boost/asio.hpp>
#include <boost/endian/arithmetic.hpp>
#include "DeskBinding.h"
#include "src/thread_safe.h"
#include "DeskCapture.h"
#include "src/rtsp.h"
#include "src/stream.h"
#include "src/globals.h"
#include "src/streaming/broadcast_send.h"
#include "src/streaming/video_pacing.h"
#include "src/streaming/measured_bitrate.h"
#include "nanors/rs.h"
#include <enet/enet.h>
#include <thread>
namespace platf {bool send(send_info_t&);bool send_batch(batched_send_info_t&);}
namespace net {
  void
  free_host(ENetHost *host) {
    std::for_each(host->peers, host->peers + host->peerCount, [](ENetPeer &peer_ref) {
      ENetPeer *peer = &peer_ref;

      if (peer) {
        enet_peer_disconnect_now(peer, 0);
      }
    });

    enet_host_destroy(host);
  }

  using peer_t=ENetPeer*;
  using packet_t=util::safe_ptr<ENetPacket,enet_packet_destroy>;
  using host_t=util::safe_ptr<ENetHost,free_host>;
  host_t host_create(const std::string& bind_addr, ENetAddress &addr,uint16_t port){
    static std::once_flag enet_init_flag;
    std::call_once(enet_init_flag, []() {
      enet_initialize();
    });

    if(enet_address_set_host(&addr, bind_addr.c_str())!=0)return {};
    enet_address_set_port(&addr, port);

    // Maximum of 128 clients, which should be enough for anyone
    auto host = host_t { enet_host_create(AF_INET, &addr, 128, 0, 0, 0) };

    // Enable opportunistic QoS tagging (automatically disables if the network appears to drop tagged packets)
    if (host) enet_socket_set_option(host->socket, ENET_SOCKOPT_QOS, 1);

    return host;
  }

}
namespace audio {using buffer_t=util::buffer_t<uint8_t>;}
#define ML_FF_SESSION_ID_V1 0x02 // Client supports X-SS-Ping-Payload and X-SS-Connect-Data

#define IDX_START_A 0
#define IDX_START_B 1
#define IDX_INVALIDATE_REF_FRAMES 2
#define IDX_LOSS_STATS 3
#define IDX_INPUT_DATA 5
#define IDX_RUMBLE_DATA 6
#define IDX_TERMINATION 7
#define IDX_PERIODIC_PING 8
#define IDX_REQUEST_IDR_FRAME 9
#define IDX_ENCRYPTED 10
#define IDX_HDR_MODE 11
#define IDX_RUMBLE_TRIGGER_DATA 12
#define IDX_SET_MOTION_EVENT 13
#define IDX_SET_RGB_LED 14
#define IDX_SET_ADAPTIVE_TRIGGERS 15
#define IDX_MIC_DATA 16
#define IDX_MIC_CONFIG 17
#define IDX_DYNAMIC_PARAM_CHANGE 18  // 统一动态参数调整消息类型（支持码率、分辨率等）
#define IDX_RESOLUTION_CHANGE 19  // 分辨率变化通知
#define IDX_CLIPBOARD 20  // Clipboard sync (Sunshine protocol extension; payload forwarded to user-session GUI agent)
#define IDX_CURSOR 21  // Local cursor mode/update (Sunshine protocol extension)
#define IDX_DS5_HAPTICS_PCM 22  // Authored DualSense actuator PCM (Sunshine protocol extension)
#define IDX_DS5_HAPTICS_IR_V2 23  // Device-independent analyzed haptics (Sunshine protocol extension)
#define IDX_TEXT_CONTEXT 24  // Remote text focus/context update (Sunshine protocol extension)
#define IDX_HOST_SESSION_STATE 25  // Host session lock state (Sunshine protocol extension)
#define IDX_DS5_OUTPUT_EXTENSION 26  // DualSense LEDs, volumes, microphone mute, routing, brightness (host to client)
#define IDX_DS5_INPUT_STATUS 27  // DualSense headset and microphone facts (client to host)

static const short packetTypes[] = {
  0x0305,  // Start A
  0x0307,  // Start B
  0x0301,  // Invalidate reference frames
  0x0201,  // Loss Stats
  0x0204,  // Frame Stats (unused)
  0x0206,  // Input data
  0x010b,  // Rumble data
  0x0109,  // Termination
  0x0200,  // Periodic Ping
  0x0302,  // IDR frame
  0x0001,  // fully encrypted
  0x010e,  // HDR mode
  0x5500,  // Rumble triggers (Sunshine protocol extension)
  0x5501,  // Set motion event (Sunshine protocol extension)
  0x5502,  // Set RGB LED (Sunshine protocol extension)
  0x5503,  // Set Adaptive triggers (Sunshine protocol extension)
  0x5504,  // Microphone data (Sunshine protocol extension)
  0x5505,  // Microphone config (Sunshine protocol extension)
  0x5506,  // Dynamic parameter change (Sunshine protocol extension) - 统一动态参数调整
  0x5507,  // Resolution change (Sunshine protocol extension) - 分辨率变化通知
  0x5508,  // Clipboard sync (Sunshine protocol extension) - opaque payload forwarded to user-session GUI agent
  0x5509,  // Local cursor mode/update (Sunshine protocol extension)
  0x550A,  // Authored DualSense haptics PCM (Sunshine protocol extension)
  0x550B,  // Device-independent DualSense haptics IR v2 (Sunshine protocol extension)
  0x550C,  // Remote text context update (Sunshine protocol extension)
  0x550E,  // Host session lock state (Sunshine protocol extension)
  0x5515,  // DualSense output extension, host to client (negotiated by x-ml-general.ds5Extensions)
  0x5516,  // DualSense input status, client to host (negotiated by x-ss-general.ds5Extensions)
};

namespace asio = boost::asio;
namespace sys = boost::system;

using asio::ip::tcp;
using asio::ip::udp;

using namespace std::literals;

namespace stream {

  std::uint32_t
  video_rtp_timestamp(
    std::chrono::steady_clock::time_point presentation_time,
    std::chrono::steady_clock::time_point epoch) {
    using signed_rtp_tick = std::chrono::duration<std::int64_t, std::ratio<1, 90000>>;
    return static_cast<std::uint32_t>(
      std::chrono::round<signed_rtp_tick>(presentation_time - epoch).count());
  }
    std::int64_t
    steady_now_ms() {
      return std::chrono::duration_cast<std::chrono::milliseconds>(
        std::chrono::steady_clock::now().time_since_epoch())
        .count();
    }
#pragma pack(push, 1)


#define FLAG_CONTAINS_PIC_DATA 0x1
#define FLAG_EOF 0x2
#define FLAG_SOF 0x4

#define NV_VIDEO_PACKET_EXTRA_FLAG_LTR_FRAME 0x1

typedef struct _NV_VIDEO_PACKET {
    uint32_t streamPacketIndex;
    uint32_t frameIndex;
    uint8_t flags;
    uint8_t extraFlags;
    uint8_t multiFecFlags;
    uint8_t multiFecBlocks;
    uint32_t fecInfo;
} NV_VIDEO_PACKET, *PNV_VIDEO_PACKET;

#define FLAG_EXTENSION 0x10

#define FIXED_RTP_HEADER_SIZE 12
#define MAX_RTP_HEADER_SIZE 16

typedef struct _RTP_PACKET {
    uint8_t header;
    uint8_t packetType;
    uint16_t sequenceNumber;
    uint32_t timestamp;
    uint32_t ssrc;
} RTP_PACKET, *PRTP_PACKET;
#define RTPA_DATA_SHARDS 4
#define RTPA_FEC_SHARDS 2
#define RTPA_TOTAL_SHARDS (RTPA_DATA_SHARDS + RTPA_FEC_SHARDS)

// Maximum number of FEC block entries to cache
#define RTPA_CACHED_FEC_BLOCK_LIMIT 4

typedef struct _AUDIO_FEC_HEADER {
    uint8_t fecShardIndex;
    uint8_t payloadType;
    uint16_t baseSequenceNumber;
    uint32_t baseTimestamp;
    uint32_t ssrc;
} AUDIO_FEC_HEADER, *PAUDIO_FEC_HEADER;
  struct video_short_frame_header_t {
    uint8_t *
    payload() {
      return (uint8_t *) (this + 1);
    }

    std::uint8_t headerType;  // Always 0x01 for short headers

    // Sunshine extension
    // Frame processing latency, in 1/10 ms units
    //     zero when the frame is repeated or there is no backend implementation
    boost::endian::little_uint16_at frame_processing_latency;

    // Currently known values:
    // 1 = Normal P-frame
    // 2 = IDR-frame
    // 4 = P-frame with intra-refresh blocks
    // 5 = P-frame after reference frame invalidation
    std::uint8_t frameType;

    // Length of the final packet payload for codecs that cannot handle
    // zero padding, such as AV1 (Sunshine extension).
    boost::endian::little_uint16_at lastPayloadLen;

    std::uint8_t unknown[2];
  };

  static_assert(
    sizeof(video_short_frame_header_t) == 8,
    "Short frame header must be 8 bytes");

  struct video_packet_raw_t {
    uint8_t *
    payload() {
      return (uint8_t *) (this + 1);
    }

    RTP_PACKET rtp;
    char reserved[4];

    NV_VIDEO_PACKET packet;
  };

  struct video_packet_enc_prefix_t {
    std::uint8_t iv[12];  // 12-byte IV is ideal for AES-GCM
    std::uint32_t frameNumber;
    std::uint8_t tag[16];
  };

  struct audio_packet_t {
    RTP_PACKET rtp;
  };

  struct control_header_v2 {
    std::uint16_t type;
    std::uint16_t payloadLength;

    uint8_t *
    payload() {
      return (uint8_t *) (this + 1);
    }
  };

  struct control_terminate_t {
    control_header_v2 header;

    std::uint32_t ec;
  };
  typedef struct control_encrypted_t {
    std::uint16_t encryptedHeaderType;  // Always LE 0x0001
    std::uint16_t length;  // sizeof(seq) + 16 byte tag + secondary header and data

    // seq is accepted as an arbitrary value in Moonlight
    std::uint32_t seq;  // Monotonically increasing sequence number (used as IV for AES-GCM)

    uint8_t *
    payload() {
      return (uint8_t *) (this + 1);
    }
    // encrypted control_header_v2 and payload data follow
  } *control_encrypted_p;

  struct audio_fec_packet_t {
    RTP_PACKET rtp;
    AUDIO_FEC_HEADER fecHeader;
  };
#pragma pack(pop)

  constexpr std::size_t
  round_to_pkcs7_padded(std::size_t size) {
    return ((size + 15) / 16) * 16;
  }
  namespace audio_payload {
    constexpr std::size_t kAc3MaxFrameBytes = 2560;  // 640 kbps * 32 ms
    constexpr std::size_t kEac3MaxFrameBytes = 1536;  // 384 kbps * 32 ms
    constexpr std::size_t kPcmS16MaxFrameBytes = 5 * 48 * 8 * sizeof(int16_t);  // 5 ms * 48 kHz * 8 ch
    constexpr std::size_t kOpusMaxFrameBytes = 1500;  // generous upper bound
    constexpr std::size_t kHeadroomBytes = 64;  // future-proofing margin
  }  // namespace audio_payload

  constexpr std::size_t MAX_AUDIO_PACKET_SIZE =
    std::max({
      audio_payload::kAc3MaxFrameBytes,
      audio_payload::kEac3MaxFrameBytes,
      audio_payload::kPcmS16MaxFrameBytes,
      audio_payload::kOpusMaxFrameBytes,
    }) +
    audio_payload::kHeadroomBytes;
  static inline int
  encode_audio(bool encrypted, const audio::buffer_t &plaintext, uint8_t *destination, crypto::aes_t &iv, crypto::cipher::cbc_t &cbc) {
    // If encryption isn't enabled
    if (!encrypted) {
      std::copy(std::begin(plaintext), std::end(plaintext), destination);
      return plaintext.size();
    }

    return cbc.encrypt(std::string_view { (char *) std::begin(plaintext), plaintext.size() }, destination, &iv);
  }

  static inline void
  while_starting_do_nothing(const session::lifecycle_t &lifecycle) {
    while (lifecycle.state() == session::state_e::STARTING) {
      std::this_thread::sleep_for(1ms);
    }
  }
  namespace fec {
    using rs_t = util::safe_ptr<reed_solomon, [](reed_solomon *rs) { reed_solomon_release(rs); }>;

    struct fec_t {
      size_t data_shards;
      size_t nr_shards;
      size_t percentage;

      size_t blocksize;
      size_t prefixsize;
      util::buffer_t<char> shards;
      util::buffer_t<char> headers;
      util::buffer_t<uint8_t *> shards_p;

      std::vector<platf::buffer_descriptor_t> payload_buffers;

      char *
      data(size_t el) {
        return (char *) shards_p[el];
      }

      char *
      prefix(size_t el) {
        return prefixsize ? &headers[el * prefixsize] : nullptr;
      }

      size_t
      size() const {
        return nr_shards;
      }
    };

    static fec_t
    encode(const std::string_view &payload, size_t blocksize, size_t fecpercentage, size_t minparityshards, size_t prefixsize) {
      auto payload_size = payload.size();

      auto pad = payload_size % blocksize != 0;

      auto aligned_data_shards = payload_size / blocksize;
      auto data_shards = aligned_data_shards + (pad ? 1 : 0);
      const auto layout = video_fec::plan_block(data_shards, fecpercentage, minparityshards);
      if (!layout) throw std::invalid_argument("Unrepresentable RS block");
      const auto parity_shards = layout->parity;
      fecpercentage = layout->percentage;

      auto nr_shards = data_shards + parity_shards;

      // If we need to store a zero-padded data shard, allocate that first to
      // to keep the shards in order and reduce buffer fragmentation
      auto parity_shard_offset = pad ? 1 : 0;
      util::buffer_t<char> shards { (parity_shard_offset + parity_shards) * blocksize };
      util::buffer_t<uint8_t *> shards_p { nr_shards };
      std::vector<platf::buffer_descriptor_t> payload_buffers;
      payload_buffers.reserve(2);

      // Point into the payload buffer for all except the final padded data shard
      auto next = payload.data();
      for (auto x = 0; x < aligned_data_shards; ++x) {
        shards_p[x] = (uint8_t *) next;
        next += blocksize;
      }
      payload_buffers.emplace_back(payload.data(), aligned_data_shards * blocksize);

      // If the last data shard needs to be zero-padded, we must use the shards buffer
      if (pad) {
        shards_p[aligned_data_shards] = (uint8_t *) &shards[0];

        // GCC doesn't figure out that std::copy_n() can be replaced with memcpy() here
        // and ends up compiling a horribly slow element-by-element copy loop, so we
        // help it by using memcpy()/memset() directly.
        auto copy_len = std::min<size_t>(blocksize, (payload.data()+payload.size()) - next);
        std::memcpy(shards_p[aligned_data_shards], next, copy_len);
        if (copy_len < blocksize) {
          // Zero any additional space after the end of the payload
          std::memset(shards_p[aligned_data_shards] + copy_len, 0, blocksize - copy_len);
        }
      }

      // Add a payload buffer describing the shard buffer
      payload_buffers.emplace_back(std::begin(shards), shards.size());

      if (fecpercentage != 0) {
        // Point into our allocated buffer for the parity shards
        for (auto x = 0; x < parity_shards; ++x) {
          shards_p[data_shards + x] = (uint8_t *) &shards[(parity_shard_offset + x) * blocksize];
        }

        // packets = parity_shards + data_shards
        rs_t rs { reed_solomon_new(data_shards, parity_shards) };

        if(!rs || reed_solomon_encode(rs.get(), shards_p.begin(), int(nr_shards), int(blocksize)))throw std::runtime_error("RS");
      }

      return {
        data_shards,
        nr_shards,
        fecpercentage,
        blocksize,
        prefixsize,
        std::move(shards),
        util::buffer_t<char> { nr_shards * prefixsize },
        std::move(shards_p),
        std::move(payload_buffers),
      };
    }
  }  // namespace fec
  std::vector<uint8_t>
  concat_and_insert(uint64_t insert_size, uint64_t slice_size, const std::string_view &data1, const std::string_view &data2) {
    auto data_size = data1.size() + data2.size();
    auto pad = data_size % slice_size != 0;
    auto elements = data_size / slice_size + (pad ? 1 : 0);

    std::vector<uint8_t> result;
    result.resize(elements * insert_size + data_size);

    auto next = std::begin(data1);
    auto end = std::end(data1);
    for (auto x = 0; x < elements; ++x) {
      void *p = &result[x * (insert_size + slice_size)];

      // For the last iteration, only copy to the end of the data
      if (x == elements - 1) {
        slice_size = data_size - (x * slice_size);
      }

      // Test if this slice will extend into the next buffer
      if (slice_size > static_cast<size_t>(end-next)) {
        // Copy the first portion from the first buffer
        auto copy_len = end - next;
        std::copy(next, end, (char *) p + insert_size);

        // Copy the remaining portion from the second buffer
        next = std::begin(data2);
        end = std::end(data2);
        std::copy(next, next + (slice_size - copy_len), (char *) p + copy_len + insert_size);
        next += slice_size - copy_len;
      }
      else {
        std::copy(next, next + slice_size, (char *) p + insert_size);
        next += slice_size;
      }
    }

    return result;
  }

  constexpr auto ping_limit=10s;
  struct packet_t {
    uint64_t index;
    bool idr;
    std::vector<uint8_t> bytes;
    std::optional<std::chrono::steady_clock::time_point> frame_timestamp;
    unsigned fec_percentage;
    bool is_idr()const{return idr;}
    uint64_t frame_index()const{return index;}
    bool after_ref_frame_invalidation=false;
    auto data() const{return bytes.data();}
    auto data_size() const{return bytes.size();}
  };
  struct session_t: std::enable_shared_from_this<session_t> {
    config_t config;

    std::thread audioThread;
    std::thread videoThread;

    std::chrono::steady_clock::time_point pingTimeout;

    // Start-up timing, logged once: when the session was created, and when its first video packet went out.
    std::chrono::steady_clock::time_point created_at { std::chrono::steady_clock::now() };
    std::atomic<bool> first_video_packet_logged { false };
    boost::asio::ip::address localAddress;
    std::string client_cert_uuid;
    std::int64_t created_at_ms { 0 };
    std::atomic<std::int64_t> last_control_activity_ms { 0 };
    std::atomic<std::int64_t> last_video_activity_ms { 0 };
    std::atomic<std::int64_t> last_audio_activity_ms { 0 };
    session::lifecycle_t lifecycle;

    struct {
      std::string ping_payload;
      std::uint64_t lowseq{};
      udp::endpoint peer;

      std::optional<crypto::cipher::gcm_t> cipher;
      std::uint64_t gcm_iv_counter;


      std::shared_ptr<safe::event_t<bool>> idr_events = std::make_shared<safe::event_t<bool>>();
    } video;

    struct {
      crypto::cipher::cbc_t cipher;
      std::string ping_payload;

      std::uint16_t sequenceNumber;
      // avRiKeyId == util::endian::big(First (sizeof(avRiKeyId)) bytes of launch_session->iv)
      std::uint32_t avRiKeyId;
      std::uint32_t timestamp;
      udp::endpoint peer;

      util::buffer_t<char> shards;
      util::buffer_t<uint8_t *> shards_p;

      audio_fec_packet_t fec_packet;
    } audio;

    struct {
      crypto::cipher::gcm_t cipher;
      crypto::aes_t legacy_input_enc_iv;  // Only used when the client doesn't support full control stream encryption
      crypto::aes_t incoming_iv;
      crypto::aes_t outgoing_iv;

      std::uint32_t connect_data;  // Used for new clients with ML_FF_SESSION_ID_V1
      std::string expected_peer_address;  // Only used for legacy clients without ML_FF_SESSION_ID_V1

      net::peer_t peer;
      std::uint32_t seq;

    } control{};
    uint32_t launch_session_id{};
    std::shared_ptr<safe::event_t<bool>> shutdown_event=std::make_shared<safe::event_t<bool>>();
    std::atomic_bool playing{},authenticated{};
    std::atomic_int fault{};
    std::atomic_uint64_t frames{},encoded{},sent{},sounds{},signal{},inputs{},dropped{},pings{};
    streaming::measured_bitrate_window_t measured_bitrate;
    asio::io_context io;
    udp::socket picture{io},sound{io};
    std::thread controlThread,sendVideo,sendAudio;
    std::shared_ptr<safe::queue_t<packet_t>> images=std::make_shared<safe::queue_t<packet_t>>(12);
    std::shared_ptr<safe::queue_t<audio::buffer_t>> samples=std::make_shared<safe::queue_t<audio::buffer_t>>(64);
    bool running()const{return lifecycle.state()==session::state_e::RUNNING;}
  };
  namespace session {
    void
    stop(session_t &session, stop_reason_e reason) {
      while_starting_do_nothing(session.lifecycle);
      if (!session.lifecycle.request_stop(reason)) {
        return;
      }
      session.shutdown_event->raise(true);

      session.images->stop();
      session.samples->stop();
    }
  }
  template <std::size_t max_payload_size>
  static inline std::string_view
  encode_control(session_t *session, const std::string_view &plaintext, std::array<std::uint8_t, max_payload_size> &tagged_cipher) {
    static_assert(
      max_payload_size >= sizeof(control_encrypted_t) + sizeof(crypto::cipher::tag_size),
      "max_payload_size >= sizeof(control_encrypted_t) + sizeof(crypto::cipher::tag_size)");

    if (session->config.controlProtocolType != 13) {
      return plaintext;
    }

    auto seq = session->control.seq++;

    auto &iv = session->control.outgoing_iv;
    if (session->config.encryptionFlagsEnabled & SS_ENC_CONTROL_V2) {
      // We use the deterministic IV construction algorithm specified in NIST SP 800-38D
      // Section 8.2.1. The sequence number is our "invocation" field and the 'CH' in the
      // high bytes is the "fixed" field. Because each client provides their own unique
      // key, our values in the fixed field need only uniquely identify each independent
      // use of the client's key with AES-GCM in our code.
      //
      // The sequence number is 32 bits long which allows for 2^32 control stream messages
      // to be sent to each client before the IV repeats.
      iv.resize(12);
      std::copy_n((uint8_t *) &seq, sizeof(seq), std::begin(iv));
      iv[10] = 'H';  // Host originated
      iv[11] = 'C';  // Control stream
    }
    else {
      // Nvidia's old style encryption uses a 16-byte IV
      iv.resize(16);

      iv[0] = (std::uint8_t) seq;
    }

    auto packet = (control_encrypted_p) tagged_cipher.data();

    auto bytes = session->control.cipher.encrypt(plaintext, packet->payload(), &iv);
    if (bytes <= 0) {
      BOOST_LOG(error) << "Couldn't encrypt control data"sv;
      return {};
    }

    std::uint16_t packet_length = bytes + crypto::cipher::tag_size + sizeof(control_encrypted_t::seq);

    packet->encryptedHeaderType = util::endian::little(0x0001);
    packet->length = util::endian::little(packet_length);
    packet->seq = util::endian::little(seq);

    return std::string_view { (char *) tagged_cipher.data(), packet_length + sizeof(control_encrypted_t) - sizeof(control_encrypted_t::seq) };
  }
  class control_server_t {
  public:

    session_t* current{};
    net::host_t _host;
    void
    map(uint16_t type, std::function<void(session_t *, const std::string_view &)> cb) {
      _map_type_cb.emplace(type, std::move(cb));
    }

    int
    send(const std::string_view &payload, net::peer_t peer) {
      auto packet = enet_packet_create(payload.data(), payload.size(), ENET_PACKET_FLAG_RELIABLE);
      if(!packet)return -1;
      if (enet_peer_send(peer, 0, packet)) {
        enet_packet_destroy(packet);

        return -1;
      }

      return 0;
    }
    void
    flush() {
      enet_host_flush(_host.get());
    }
    std::unordered_map<std::uint16_t, std::function<void(session_t *, const std::string_view &)>> _map_type_cb;

    session_t* get_session(net::peer_t peer,uint32_t connect_data) {
      auto session_p=current;
      if(session_p->control.peer)return session_p->control.peer==peer?session_p:nullptr;
      if(peer->address.address.ss_family!=AF_INET ||
          reinterpret_cast<sockaddr_in*>(&peer->address.address)->sin_addr.s_addr!=htonl(asio::ip::make_address_v4(session_p->control.expected_peer_address).to_uint()))return nullptr;
      if (session_p->config.mlFeatureFlags & ML_FF_SESSION_ID_V1) {
        if (session_p->control.connect_data != connect_data) {
          return nullptr;
        }
        else {
          BOOST_LOG(debug) << "Initialized new control stream session by connect data match [v2]"sv;
        }
      }
      session_p->control.peer = peer;
      return session_p;

    }
  void
  call(std::uint16_t type, session_t *session, const std::string_view &payload, bool reinjected) {
    // If we are using the encrypted control stream protocol, drop any messages that come off the wire unencrypted
    if (session->config.controlProtocolType == 13 && !reinjected && type != packetTypes[IDX_ENCRYPTED]) {
      BOOST_LOG(error) << "Dropping unencrypted message on encrypted control stream: "sv << util::hex(type).to_string_view();
      return;
    }

    auto cb = _map_type_cb.find(type);
    if (cb == std::end(_map_type_cb)) {
    }
    else {
      cb->second(session, payload);
    }
  }

  void
  iterate(std::chrono::milliseconds timeout) {
    ENetEvent event;
    auto res = enet_host_service(_host.get(), &event, timeout.count());

    if (res > 0) {
      auto session = get_session(event.peer, event.data);
      if (!session) {
        enet_peer_disconnect_now(event.peer, 0);

        return;
      }

      session->pingTimeout = std::chrono::steady_clock::now() + ping_limit;
      switch (event.type) {
        case ENET_EVENT_TYPE_RECEIVE: {
          net::packet_t packet { event.packet };


        if(packet->dataLength<2)return;
          auto type = *(std::uint16_t *) packet->data;
          std::string_view payload { (char *) packet->data + sizeof(type), packet->dataLength - sizeof(type) };

          call(type, session, payload, false);
        } break;
        case ENET_EVENT_TYPE_CONNECT:
          BOOST_LOG(info) << "CLIENT CONNECTED"sv;
          break;
        case ENET_EVENT_TYPE_DISCONNECT:
          session->control.peer=nullptr;
          BOOST_LOG(info) << "CLIENT DISCONNECTED"sv;
          // No more clients to send video data to ^_^
          session::stop(*session, session::stop_reason_e::control_disconnect);
          break;
        case ENET_EVENT_TYPE_NONE:
          break;
      }
    }
  }

  };
  void controlBroadcastThread(control_server_t* server) {
    server->map(packetTypes[IDX_PERIODIC_PING], [](session_t *session, const std::string_view &payload) {
      BOOST_LOG(verbose) << "type [IDX_PERIODIC_PING]"sv;
    });

    server->map(packetTypes[IDX_START_A], [&](session_t *session, const std::string_view &payload) {
      BOOST_LOG(debug) << "type [IDX_START_A]"sv;
    });

    server->map(packetTypes[IDX_START_B], [&](session_t *session, const std::string_view &payload) {
      BOOST_LOG(debug) << "type [IDX_START_B]"sv;
    });
    server->map(packetTypes[IDX_REQUEST_IDR_FRAME], [&](session_t *session, const std::string_view &payload) {
      BOOST_LOG(debug) << "type [IDX_REQUEST_IDR_FRAME]"sv;

      session->video.idr_events->raise(true);
    });

    server->map(packetTypes[IDX_INVALIDATE_REF_FRAMES],[](session_t* session,const std::string_view&){
      session->video.idr_events->raise(true);
    });
    server->map(packetTypes[IDX_ENCRYPTED], [server](session_t *session, const std::string_view &payload) {
      BOOST_LOG(verbose) << "type [IDX_ENCRYPTED]"sv;


      if(payload.size()<sizeof(control_encrypted_t)-2)return;
      auto header = (control_encrypted_p) (payload.data() - 2);

      auto length = util::endian::little(header->length);
      auto seq = util::endian::little(header->seq);


      if(size_t(length)+2!=payload.size())return;
      if (length < (16 + 4 + 4)) {
        BOOST_LOG(warning) << "Control: Runt packet"sv;
        return;
      }

      auto tagged_cipher_length = length - 4;
      std::string_view tagged_cipher { (char *) header->payload(), (size_t) tagged_cipher_length };

      auto &cipher = session->control.cipher;
      auto &iv = session->control.incoming_iv;
      if (session->config.encryptionFlagsEnabled & SS_ENC_CONTROL_V2) {
        // We use the deterministic IV construction algorithm specified in NIST SP 800-38D
        // Section 8.2.1. The sequence number is our "invocation" field and the 'CC' in the
        // high bytes is the "fixed" field. Because each client provides their own unique
        // key, our values in the fixed field need only uniquely identify each independent
        // use of the client's key with AES-GCM in our code.
        //
        // The sequence number is 32 bits long which allows for 2^32 control stream messages
        // to be received from each client before the IV repeats.
        iv.resize(12);
        std::copy_n((uint8_t *) &seq, sizeof(seq), std::begin(iv));
        iv[10] = 'C';  // Client originated
        iv[11] = 'C';  // Control stream
      }
      else {
        // Nvidia's old style encryption uses a 16-byte IV
        iv.resize(16);

        iv[0] = (std::uint8_t) seq;
      }

      std::vector<uint8_t> plaintext;
      if (cipher.decrypt(tagged_cipher, plaintext, &iv)) {
        // something went wrong :(

        BOOST_LOG(error) << "Failed to verify tag"sv;

        session::stop(*session, session::stop_reason_e::protocol_error);
        return;
      }


      if(plaintext.size()<4)return;
      session->authenticated=true;
      auto type = *(std::uint16_t *) plaintext.data();
      std::string_view next_payload { (char *) plaintext.data() + 4, plaintext.size() - 4 };

      if (type == packetTypes[IDX_ENCRYPTED]) {
        BOOST_LOG(error) << "Bad packet type [IDX_ENCRYPTED] found"sv;
        session::stop(*session, session::stop_reason_e::protocol_error);
        return;
      }

      // IDX_INPUT_DATA callback will attempt to decrypt unencrypted data, therefore we need pass it directly
      if (type == packetTypes[IDX_INPUT_DATA]) {
        plaintext.erase(std::begin(plaintext), std::begin(plaintext) + 4);

        if(session->playing && session->running() && desk::dispatch(plaintext))++session->inputs;
      }
      else {
        server->call(type, session, next_payload, true);
      }
    });

    auto session=server->current;
    while_starting_do_nothing(session->lifecycle);
    auto reset=util::fail_guard([]{desk::release_input();});
    while(session->running()){
      server->iterate(8ms);
      auto now=std::chrono::steady_clock::now();
          if (now > session->pingTimeout) {
            session::stop(*session, session::stop_reason_e::control_timeout);
          }

    }
    std::uint32_t reason = 0x80030023;

    control_terminate_t plaintext;
    plaintext.header.type = packetTypes[IDX_TERMINATION];
    plaintext.header.payloadLength = sizeof(plaintext.ec);
    plaintext.ec = util::endian::big<uint32_t>(reason);

    std::array<std::uint8_t,
      sizeof(control_encrypted_t) + crypto::cipher::round_to_pkcs7_padded(sizeof(plaintext)) + crypto::cipher::tag_size>
      encrypted_payload;
      if (session->control.peer) {
        auto payload = encode_control(session, util::view(plaintext), encrypted_payload);

      if(!payload.empty() && !server->send(payload,session->control.peer)){
        server->flush();
        // Let the reliable termination reach V+ before the per-session host is destroyed.
        enet_peer_disconnect_later(session->control.peer,0);
        auto deadline=std::chrono::steady_clock::now()+300ms;
        ENetEvent e{};
        while(std::chrono::steady_clock::now()<deadline){
          if(enet_host_service(server->_host.get(),&e,10)<=0)continue;
          if(e.type==ENET_EVENT_TYPE_RECEIVE)enet_packet_destroy(e.packet);
          if(e.type==ENET_EVENT_TYPE_DISCONNECT && e.peer==session->control.peer)break;
        }
      }
    }
    server->flush();
  }
  void
  note_measured_send(session_t *session, std::uint64_t bytes) {
    if (session == nullptr || bytes == 0) {
      return;
    }
    const auto now = steady_now_ms();
    session->measured_bitrate.add_bytes(bytes, now > 0 ? static_cast<std::uint64_t>(now) : 0);
  }

  void videoBroadcastThread(session_t* session){
    auto& sock=session->picture;
    auto packets=session->images;
    auto video_epoch = std::chrono::steady_clock::now();
    crypto::aes_t iv(12);
    streaming::video_pacer_t video_pacer;

    while(auto packet=packets->pop()){
      if(!session->running())break;
      auto lowseq=session->video.lowseq;
      auto peer_address = session->video.peer.address();
      const auto peer_port = session->video.peer.port();

      const auto& source_address=session->localAddress;
      std::string_view payload { reinterpret_cast<const char *>(packet->data()), packet->data_size() };

      const auto encoded_bytes=payload.size();
      const bool is_pyrowave=false,prefix=false;
      const size_t already_sent=0;
      unsigned requested_fec=0,fecPercentage=0;
      video_short_frame_header_t frame_header = {};
      frame_header.headerType = 0x01;  // Short header type
      frame_header.frameType = packet->is_idr()                     ? 2 :
                               packet->after_ref_frame_invalidation ? 5 :
                                                                      1;
      if (!is_pyrowave) {
        frame_header.lastPayloadLen = (payload.size() + sizeof(frame_header)) %
                                      (session->config.packetsize - sizeof(NV_VIDEO_PACKET));
        if (frame_header.lastPayloadLen == 0) {
          frame_header.lastPayloadLen = session->config.packetsize - sizeof(NV_VIDEO_PACKET);
        }
      }
      auto blocksize = session->config.packetsize + MAX_RTP_HEADER_SIZE;
      auto payload_blocksize = blocksize - sizeof(video_packet_raw_t);
      std::vector<uint8_t> payload_new;
        payload_new = concat_and_insert(sizeof(video_packet_raw_t), payload_blocksize,
          std::string_view { (char *) &frame_header, sizeof(frame_header) }, payload);
      payload = std::string_view { (char *) payload_new.data(), payload_new.size() };

      const auto frame_data = prefix ? encoded_bytes / payload_blocksize : (payload.size() + blocksize - 1) / blocksize;
      if (!is_pyrowave) {
        const auto now = steady_now_ms();
        requested_fec = session->config.fec_control->percentage(frame_data, session->config.minRequiredFecPackets, now);
        session->config.monitor.bitrate_budget->observe_fec(requested_fec, now);
        // Higher protection requires a successfully lowered encoder target.
        // Buffered frames retain the allowance from their own submission.
        fecPercentage = std::min(requested_fec, packet->fec_percentage);
      }
      const auto layout = video_fec::plan(frame_data, fecPercentage, session->config.minRequiredFecPackets);
      if (!layout) {
        BOOST_LOG(error) << "Encoded frame exceeds the existing RS wire limits: session=" << session->launch_session_id
                         << ", frame=" << packet->frame_index()
                         << ", idr=" << packet->is_idr() << ", encoded_bytes=" << encoded_bytes
                         << ", data_packets=" << frame_data << ", packet_size=" << session->config.packetsize;
        continue;
      }
      if (layout->skipped) {
        BOOST_LOG(warning) << "Skipping FEC for frame whose requested protection cannot fit the existing RS blocks: session=" << session->launch_session_id
                           << ", frame=" << packet->frame_index()
                           << ", idr=" << packet->is_idr() << ", encoded_bytes=" << encoded_bytes
                           << ", data_packets=" << frame_data << ", packet_size=" << session->config.packetsize
                           << ", requested_fec=" << requested_fec << "%, planned_fec=" << fecPercentage
                           << "% (submitted allowance=" << packet->fec_percentage
                           << "%), encoder_kbps=" << session->config.monitor.bitrate_budget->applied().encoder_kbps;
        fecPercentage = 0;
      }
      const auto fec_blocks_needed = layout->count;
      const auto fec_blocks = video_fec::slice_blocks(*layout, payload, already_sent / payload_blocksize, blocksize);

      const auto frame_send_begin = std::chrono::steady_clock::now();
        size_t send_batch_size = 64 * 1024 / blocksize;
        // Also don't exceed 64 packets, which can happen when Moonlight requests
        // unusually small packet size.
        // Generic Segmentation Offload on Linux can't do more than 64.
        send_batch_size = std::min<size_t>(64, send_batch_size);

        const auto measured_kbps = session->measured_bitrate.kbps(steady_now_ms());
        const auto configured_kbps = session->config.monitor.bitrate_budget->applied().encoder_kbps;

      auto frame_interval=streaming::video_frame_interval(session->config.monitor.get_effective_framerate());
        const auto wire_bytes = streaming::video_pacing_wire_bytes(*layout, blocksize);
        const auto now = std::chrono::steady_clock::now();
        const auto pacing = video_pacer.begin_frame(
          now,
          packets->peek(),
          streaming::should_pace_video_frame(
            packet->is_idr(), encoded_bytes, static_cast<std::size_t>(std::max(0, 64*1024))),
          streaming::video_pacing_rate_bps(measured_kbps, configured_kbps),
          wire_bytes,
          frame_interval);

        size_t ratecontrol_frame_packets_sent = 0;

      auto presentation_time=packet->frame_timestamp.value_or(pacing.start);
      bool direct_usb_frame_failed=false;
        const auto timestamp = video_rtp_timestamp(presentation_time, video_epoch);

        std::size_t frame_sent_packets = 0;  // packets of this frame that reached the socket: a frame that could not be sent is not a sent frame
        auto next_block = 0;
        std::for_each(fec_blocks.begin(), fec_blocks.begin() + fec_blocks_needed, [&](const video_fec::block_slice_t &slice) {
          const auto blockIndex = next_block++;
          const auto current_payload = slice.payload;
          if (direct_usb_frame_failed || current_payload.empty()) return;
          auto packets = (current_payload.size() + (blocksize - 1)) / blocksize;

          for (int x = 0; x < packets && !direct_usb_frame_failed; ++x) {
            auto *inspect = (video_packet_raw_t *) &current_payload[x * blocksize];

            inspect->packet.frameIndex = packet->frame_index();
            inspect->packet.streamPacketIndex = ((uint32_t) lowseq + x) << 8;

            // Match multiFecFlags with Moonlight
            inspect->packet.multiFecFlags = 0x10;
            inspect->packet.multiFecBlocks = (blockIndex << 4) | ((fec_blocks_needed - 1) << 6);

            inspect->packet.flags = FLAG_CONTAINS_PIC_DATA;
            if (x + slice.first_shard == 0) {
              inspect->packet.flags |= FLAG_SOF;
            }
            if (x + slice.first_shard + 1 == layout->blocks[blockIndex].data) {
              inspect->packet.flags |= FLAG_EOF;
            }
          }
          auto shards = fec::encode(current_payload, blocksize, fecPercentage, session->config.minRequiredFecPackets,
            session->video.cipher ? sizeof(video_packet_enc_prefix_t) : 0);
          auto batch_info = platf::batched_send_info_t {
            shards.headers.begin(),
            shards.prefixsize,
            shards.payload_buffers,
            shards.blocksize,
            0,
            0,
            (uintptr_t) sock.native_handle(),
            peer_address,
            peer_port,
            source_address,
          };

          size_t next_shard_to_send = 0;

          // set FEC info now that we know for sure what our percentage will be for this frame
          for (auto x = 0; x < shards.size() && !direct_usb_frame_failed; ++x) {
            auto *inspect = (video_packet_raw_t *) shards.data(x);

            inspect->packet.fecInfo =
              ((x + slice.first_shard) << 12 |
                static_cast<uint32_t>(layout->blocks[blockIndex].data) << 22 |
                shards.percentage << 4);

            inspect->rtp.header = 0x80 | FLAG_EXTENSION;
            inspect->rtp.sequenceNumber = util::endian::big<uint16_t>(lowseq + x);
            inspect->rtp.timestamp = util::endian::big<uint32_t>(timestamp);

            inspect->packet.multiFecBlocks = (blockIndex << 4) | ((fec_blocks_needed - 1) << 6);
            inspect->packet.frameIndex = packet->frame_index();

            // Encrypt this shard if video encryption is enabled
            if (session->video.cipher) {
              // We use the deterministic IV construction algorithm specified in NIST SP 800-38D
              // Section 8.2.1. The sequence number is our "invocation" field and the 'V' in the
              // high bytes is the "fixed" field. Because each client provides their own unique
              // key, our values in the fixed field need only uniquely identify each independent
              // use of the client's key with AES-GCM in our code.
              //
              // The IV counter is 64 bits long which allows for 2^64 encrypted video packets
              // to be sent to each client before the IV repeats.
              std::copy_n((uint8_t *) &session->video.gcm_iv_counter, sizeof(session->video.gcm_iv_counter), std::begin(iv));
              iv[11] = 'V';  // Video stream
              session->video.gcm_iv_counter++;

              // Encrypt the target buffer in place
              auto *prefix = (video_packet_enc_prefix_t *) shards.prefix(x);
              prefix->frameNumber = packet->frame_index();
              std::copy(std::begin(iv), std::end(iv), prefix->iv);
              if(session->video.cipher->encrypt(std::string_view { (char *) inspect, (size_t) blocksize },
                prefix->tag, (uint8_t *) inspect, &iv)<0)throw std::runtime_error("video cipher");
            }

            if (x - next_shard_to_send + 1 >= send_batch_size ||
                x + 1 == shards.size()) {
              // Do pacing within the frame.
              // Also trigger pacing before the first send_batch() of the frame
              // to account for the last send_batch() of the previous frame.
              if (pacing.paced) {
                const auto due = video_pacer.due(pacing, ratecontrol_frame_packets_sent, blocksize);
                const auto send_now = std::chrono::steady_clock::now();
                if (send_now < due) std::this_thread::sleep_for(due - send_now);
              }

              if (session->lifecycle.state() != session::state_e::RUNNING) return;
              size_t current_batch_size = x - next_shard_to_send + 1;
              batch_info.block_offset = next_shard_to_send;
              batch_info.block_count = current_batch_size;

              std::size_t sent_packets = 0;
              std::size_t dropped_packets = 0;
              {
                const auto result = streaming::submit_video_batch(batch_info, [&] { return session->lifecycle.state() == session::state_e::RUNNING; }, platf::send_batch, platf::send);
                sent_packets = result.sent;
                dropped_packets = result.dropped_for_backpressure;
              }

      session->dropped+=dropped_packets;
              frame_sent_packets += sent_packets;
              if (sent_packets != 0) {
                note_measured_send(session, static_cast<std::uint64_t>(shards.prefixsize + shards.blocksize) * sent_packets);
              }
              ratecontrol_frame_packets_sent += current_batch_size;
              next_shard_to_send = x + 1;
            }
          }

          // remember this in case the next frame comes immediately
          video_pacer.end_frame(pacing, ratecontrol_frame_packets_sent, blocksize, std::chrono::steady_clock::now());
          lowseq += shards.size();
        });

        session->video.lowseq = lowseq;

      if(frame_sent_packets)++session->sent;
    }
  }
  void audioBroadcastThread(session_t *session) {
    auto& sock=session->sound;
    auto packets=session->samples;
    audio_packet_t audio_packet;
    fec::rs_t rs { reed_solomon_new(RTPA_DATA_SHARDS, RTPA_FEC_SHARDS) };
    crypto::aes_t iv(16);

    if(!rs)throw std::runtime_error("audio RS");
    const unsigned char parity[] = { 0x77, 0x40, 0x38, 0x0e, 0xc7, 0xa7, 0x0d, 0x6c };
    memcpy(rs.get()->p, parity, sizeof(parity));

    audio_packet.rtp.header = 0x80;
    audio_packet.rtp.packetType = 97;
    audio_packet.rtp.ssrc = 0;
    while (auto packet = packets->pop()) {

      if(!session->running())break;
      auto& packet_data=*packet;
      auto peer_address = session->audio.peer.address();
      const auto peer_port = session->audio.peer.port();

      const auto& source_address=session->localAddress;
      auto sequenceNumber = session->audio.sequenceNumber;
      auto timestamp = session->audio.timestamp;

      *(std::uint32_t *) iv.data() = util::endian::big<std::uint32_t>(session->audio.avRiKeyId + sequenceNumber);

      auto &shards_p = session->audio.shards_p;

      bool audio_encryption_enabled = (session->config.encryptionFlagsEnabled & SS_ENC_AUDIO)!=0;
      auto bytes = encode_audio(audio_encryption_enabled, packet_data,
        shards_p[sequenceNumber % RTPA_DATA_SHARDS], iv, session->audio.cipher);
      if (bytes < 0) {
        BOOST_LOG(error) << "Couldn't encode audio packet"sv;

        throw std::runtime_error("audio cipher");
      }
      audio_packet.rtp.sequenceNumber = util::endian::big(sequenceNumber);
      audio_packet.rtp.timestamp = util::endian::big(timestamp);

      session->audio.sequenceNumber++;
      session->audio.timestamp += session->config.audio.packetDuration;
      const auto send_audio = [&](platf::send_info_t &info) {
        // The audio peer's port stays 0 until the client's audio ping arrives.
        const bool sent = peer_port != 0 && session->lifecycle.state() == session::state_e::RUNNING && platf::send(info);
        streaming::account_audio_datagram(
          sent, info.would_block,
          [&] { note_measured_send(session, info.header_size + static_cast<std::uint64_t>(info.payload_size)); },

          [&]{++session->dropped;},[]{});
      };
        auto send_info = platf::send_info_t {
          (const char *) &audio_packet,
          sizeof(audio_packet),
          (const char *) shards_p[sequenceNumber % RTPA_DATA_SHARDS],
          (size_t) bytes,
          (uintptr_t) sock.native_handle(),
          peer_address,
          peer_port,
          source_address,
        };
        send_audio(send_info);

        auto &fec_packet = session->audio.fec_packet;
        // initialize the FEC header at the beginning of the FEC block
        if (sequenceNumber % RTPA_DATA_SHARDS == 0) {
          fec_packet.fecHeader.baseSequenceNumber = util::endian::big(sequenceNumber);
          fec_packet.fecHeader.baseTimestamp = util::endian::big(timestamp);
        }

        // generate parity shards at the end of the FEC block
        if ((sequenceNumber + 1) % RTPA_DATA_SHARDS == 0) {
          reed_solomon_encode(rs.get(), shards_p.begin(), RTPA_TOTAL_SHARDS, bytes);

          for (auto x = 0; x < RTPA_FEC_SHARDS; ++x) {
            fec_packet.rtp.sequenceNumber = util::endian::big<std::uint16_t>(sequenceNumber + x + 1);
            fec_packet.fecHeader.fecShardIndex = x;

            auto send_info = platf::send_info_t {
              (const char *) &fec_packet,
              sizeof(fec_packet),
              (const char *) shards_p[RTPA_DATA_SHARDS + x],
              (size_t) bytes,
              (uintptr_t) sock.native_handle(),
              peer_address,
              peer_port,
              source_address,
            };
            send_audio(send_info);
            BOOST_LOG(verbose) << "Audio FEC ["sv << (sequenceNumber & ~(RTPA_DATA_SHARDS - 1)) << ' ' << x << "] ::  send..."sv;
          }
        }

    }
  }

  // One queue owner per socket. Feed the original ping validation directly from this socket.
  int recv_ping(session_t* session,udp::socket& sock,std::string_view expected_payload,udp::endpoint& peer){
    bool validated=false;
    auto start_time = std::chrono::steady_clock::now();
    auto current_time = start_time;

    while (session->running() && current_time - start_time < ping_limit) {

      current_time=std::chrono::steady_clock::now();
      if(!session->playing||!session->authenticated){std::this_thread::sleep_for(2ms);continue;}
      udp::endpoint recv_peer;
      std::array<char,2048> data{};
      sys::error_code ec;
      auto n=sock.receive_from(asio::buffer(data),recv_peer,0,ec);
      if(ec){std::this_thread::sleep_for(2ms);continue;}
      if(recv_peer.address()!=peer.address())continue;
      std::string msg(data.data(),n);
      ++session->pings;
      if(msg.find(expected_payload)==std::string::npos)continue;
      peer = recv_peer;
      validated = true;
      return 0;
    }
    return -1;
  }
  void
  videoThread(session_t *session) {

    auto global_shutdown_event=session->shutdown_event;
    auto fg = util::fail_guard([&]() {
      const auto reason = global_shutdown_event->peek() ? session::stop_reason_e::host_terminate : session::stop_reason_e::video_ended;
      session::stop(*session, reason);
    });

    while_starting_do_nothing(session->lifecycle);

    if(recv_ping(session,session->picture,session->video.ping_payload,session->video.peer))return;
    desk::Picture output{
      [=]{return session->running();},
      [=](int n,bool idr,const uint8_t* bytes,size_t size,auto at){
        auto& budget=*session->config.monitor.bitrate_budget;
        session->images->raise(packet_t{uint64_t(n),idr,{bytes,bytes+size},at,budget.applied().fec_percentage});
        ++session->frames;session->encoded+=size;
      },[=]{return session->video.idr_events->peek();},[=]{session->video.idr_events->pop();}
    };
    desk::capture_video(session->config.monitor,output);
  }
  void
  audioThread(session_t *session) {

    auto global_shutdown_event=session->shutdown_event;
    auto fg = util::fail_guard([&]() {
      const auto reason = global_shutdown_event->peek() ? session::stop_reason_e::host_terminate : session::stop_reason_e::audio_ended;
      session::stop(*session, reason);
    });

    while_starting_do_nothing(session->lifecycle);

    if(recv_ping(session,session->sound,session->audio.ping_payload,session->audio.peer))return;
    desk::Sound output{
      [=](const uint8_t* bytes,int len){
        audio::buffer_t data{size_t(len)};std::copy_n(bytes,len,data.begin());
        session->samples->raise(std::move(data));++session->sounds;
      },[=]{++session->signal;},session->shutdown_event.get()
    };
    auto& ac=session->config.audio;
    desk::capture_audio(output,ac.channels,ac.high_quality,ac.packetDuration,ac.continuous);
  }
  namespace session {
    std::shared_ptr<session_t>
    alloc(config_t &config, rtsp_stream::launch_session_t &launch_session) {
      auto session = std::make_shared<session_t>();
      session->launch_session_id = launch_session.id;
      session->created_at_ms = steady_now_ms();
      session->client_cert_uuid = launch_session.client_cert_uuid;
      session->config = config;
      session->control.connect_data = launch_session.control_connect_data;
      session->control.legacy_input_enc_iv = launch_session.iv;
      session->control.cipher = crypto::cipher::gcm_t {
        launch_session.gcm_key, false
      };
      session->video.lowseq = 0;
      session->video.ping_payload = launch_session.av_ping_payload;
      if (config.encryptionFlagsEnabled & SS_ENC_VIDEO) {
        BOOST_LOG(info) << "Video encryption enabled"sv;
        session->video.cipher = crypto::cipher::gcm_t {
          launch_session.gcm_key, false
        };
        session->video.gcm_iv_counter = 0;
      }
      constexpr auto max_block_size = crypto::cipher::round_to_pkcs7_padded(MAX_AUDIO_PACKET_SIZE);

      util::buffer_t<char> shards { RTPA_TOTAL_SHARDS * max_block_size };
      util::buffer_t<uint8_t *> shards_p { RTPA_TOTAL_SHARDS };

      for (auto x = 0; x < RTPA_TOTAL_SHARDS; ++x) {
        shards_p[x] = (uint8_t *) &shards[x * max_block_size];
      }

      // Audio FEC spans multiple audio packets,
      // therefore its session specific
      session->audio.shards = std::move(shards);
      session->audio.shards_p = std::move(shards_p);

      session->audio.fec_packet.rtp.header = 0x80;
      session->audio.fec_packet.rtp.packetType = 127;
      session->audio.fec_packet.rtp.timestamp = 0;
      session->audio.fec_packet.rtp.ssrc = 0;

      session->audio.fec_packet.fecHeader.payloadType = 97;
      session->audio.fec_packet.fecHeader.ssrc = 0;

      session->audio.cipher = crypto::cipher::cbc_t {
        launch_session.gcm_key, true
      };

      session->audio.ping_payload = launch_session.av_ping_payload;
      std::uint32_t av_ri_key_id_be;
      std::memcpy(&av_ri_key_id_be, launch_session.iv.data(), sizeof(av_ri_key_id_be));
      session->audio.avRiKeyId = util::endian::big(av_ri_key_id_be);
      session->audio.sequenceNumber = 0;
      session->audio.timestamp = 0;
      session->control.peer = nullptr;
      return session;
    }

    void join(session_t& session){
      if(session.videoThread.joinable())
        session.videoThread.join();

      if(session.audioThread.joinable())
        session.audioThread.join();

      if(session.controlThread.joinable())session.controlThread.join();
      if(session.sendVideo.joinable())session.sendVideo.join();
      if(session.sendAudio.joinable())session.sendAudio.join();
      session.lifecycle.set_state(state_e::STOPPED);
    }
    int start(session_t &session,const std::string& addr_string,const std::string& bind_addr_str) {
      session.control.expected_peer_address = addr_string;
      auto addr = boost::asio::ip::make_address(addr_string);
      session.video.peer.address(addr);
      session.video.peer.port(0);
      session.audio.peer.address(addr);
      session.audio.peer.port(0);
      session.pingTimeout = std::chrono::steady_clock::now() + ping_limit;

      auto server=std::make_shared<control_server_t>();
      server->current=&session;
      auto protocol=udp::v4();
    auto control_port = desk::port + (CONTROL_PORT);
    auto video_port = desk::port + (VIDEO_STREAM_PORT);
    auto audio_port = desk::port + (AUDIO_STREAM_PORT);

      ENetAddress address{};
      server->_host=net::host_create(bind_addr_str,address,control_port);
      if(!server->_host)return -1;
    boost::system::error_code ec;
    session.picture.open(protocol, ec);
    if (ec) {
      BOOST_LOG(fatal) << "Couldn't open socket for Video server: "sv << ec.message();

      return -1;
    }

    // Set video socket send buffer size (SO_SENDBUF) to 1MB
    try {
      session.picture.set_option(boost::asio::socket_base::send_buffer_size(1024 * 1024));
    }
    catch (...) {
      BOOST_LOG(error) << "Failed to set video socket send buffer size (SO_SENDBUF)";
    }
    const auto bind_addr = boost::asio::ip::make_address(bind_addr_str, ec);
    if (ec) {
      BOOST_LOG(fatal) << "Invalid bind address: "sv << bind_addr_str << " - " << ec.message();
      return -1;
    }

    session.picture.bind(udp::endpoint(bind_addr, video_port), ec);
    if (ec) {
      BOOST_LOG(fatal) << "Couldn't bind Video server to port ["sv << video_port << "]: "sv << ec.message();

      return -1;
    }

    session.sound.open(protocol, ec);
    if (ec) {
      BOOST_LOG(fatal) << "Couldn't open socket for Audio server: "sv << ec.message();

      return -1;
    }

    session.sound.bind(udp::endpoint(bind_addr, audio_port), ec);
    if (ec) {
      BOOST_LOG(fatal) << "Couldn't bind Audio server to port ["sv << audio_port << "]: "sv << ec.message();

      return -1;
    }
    session.picture.non_blocking(true, ec);
    if (!ec) session.sound.non_blocking(true, ec);
    if (ec) {
      BOOST_LOG(error) << "Could not configure nonblocking media sockets: " << ec.message();
      session.picture.close(ec);
      session.sound.close(ec);
      return -1;
    }

      session.localAddress=bind_addr;
      auto worker=[&session](auto action,int fault){
        return std::thread([&session,action,fault]{
          while_starting_do_nothing(session.lifecycle);
          try{action();}catch(...){session.fault=fault;stop(session,stop_reason_e::protocol_error);}
        });
      };
      session.lifecycle.set_state(state_e::STARTING);
      auto starting_guard = util::fail_guard([&]() {
        session.lifecycle.set_state(state_e::RUNNING);
      });

      session.controlThread=worker([server]{controlBroadcastThread(server.get());},1);
      session.sendAudio=worker([&session]{audioBroadcastThread(&session);},2);
      session.sendVideo=worker([&session]{videoBroadcastThread(&session);},3);
      session.audioThread=worker([&session]{audioThread(&session);},4);
      session.videoThread=worker([&session]{videoThread(&session);},5);
      session.lifecycle.set_state(state_e::RUNNING);
      starting_guard.disable();

      return 0;
    }

  }
}
namespace desk {
  using namespace stream;
  static std::mutex gate;
  static std::shared_ptr<session_t> current;
  static std::string granted;
  static std::chrono::steady_clock::time_point until;
  static nlohmann::json last;
  static auto snapshot(session_t& m){
    return nlohmann::json{
      {"running",m.running()},{"play",m.playing.load()},{"auth",m.authenticated.load()},
      {"frames",m.frames.load()},{"bytes",m.encoded.load()},{"sent",m.sent.load()},
      {"opus",m.sounds.load()},{"signal",m.signal.load()},{"inputs",m.inputs.load()},
      {"elapsed",steady_now_ms()-m.created_at_ms},{"kbps",m.measured_bitrate.kbps(steady_now_ms())},
      {"fault",m.fault.load()},{"drops",m.dropped.load()},{"pings",m.pings.load()},
      {"reason",int(m.lifecycle.snapshot().stop_reason)}};
  }
  static void retire(){
    if(!current)return;
    session::stop(*current,session::stop_reason_e::host_terminate);
    session::join(*current);
    last=snapshot(*current);
    current.reset();
  }
  void end_stream(){
    std::lock_guard lock(gate);
    granted.clear();retire();
  }
  bool permit(const std::string& client,bool enable){
    std::lock_guard lock(gate);
    if(!enable){granted.clear();retire();return true;}
    if(current && current->running())return false;
    retire();
    if(client.empty()||!nvhttp::is_client_enabled(client))return false;
    granted=client;until=std::chrono::steady_clock::now()+60s;last=nullptr;
    return true;
  }
  void poll_media(nlohmann::json& data){
    std::lock_guard lock(gate);
    if(current&&!current->running())retire();
    if(until<=std::chrono::steady_clock::now())granted.clear();
    data["grant"]=current?current->client_cert_uuid:granted;
    data["media"]=current?snapshot(*current):last;
  }
  bool started(uint32_t id){
    std::lock_guard lock(gate);
    return current && current->launch_session_id==id && current->running();
  }
  bool play(uint32_t id){
    std::lock_guard lock(gate);
    if(!current || current->launch_session_id!=id || !current->running() ||
       !nvhttp::is_client_enabled(current->client_cert_uuid))return false;
    current->playing=true;
    return true;
  }
  int begin(rtsp_stream::launch_session_t& launch,stream::config_t& config,const std::string& addr,const std::string& local){
    std::lock_guard lock(gate);
    if(current&&current->running())return 409;
    retire();
    if(granted.empty()||granted!=launch.client_cert_uuid||until<=std::chrono::steady_clock::now()||
       launch.created<std::chrono::steady_clock::time_point(until-60s)||
       !nvhttp::is_client_enabled(granted)||launch.rtsp_peer_address!=addr)return 403;
    granted.clear();
    if(config.controlProtocolType!=13 || (config.encryptionFlagsEnabled&7)!=7 ||
       !(config.mlFeatureFlags&ML_FF_SESSION_ID_V1)||!launch.rtsp_cipher||!launch.setup_audio||
       !launch.setup_control||!launch.setup_video||launch.av_ping_payload.empty())return 461;
    try{
      current=session::alloc(config,launch);
      if(!session::start(*current,addr,local))return 200;
    }catch(...){}
    retire();return 500;
  }
}
