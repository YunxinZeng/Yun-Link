// SPDX-License-Identifier: GPL-3.0-only
// Foundation and moonlight-common-c excerpts. See tools/import_shards.py.
#include "src/utility.h"
#include "src/streaming/fec.h"
#include "nanors/rs.h"
#include "ShardCheck.h"
#include <boost/endian/arithmetic.hpp>
#include <algorithm>
#include <cstring>
#include <vector>
namespace platf {
  struct buffer_descriptor_t {
    const char *buffer;
    size_t size;

    // Constructors required for emplace_back() prior to C++20
    buffer_descriptor_t(const char *buffer, size_t size):
        buffer(buffer),
        size(size) {
    }

    buffer_descriptor_t():
        buffer(nullptr),
        size(0) {
    }
  };

}
namespace local_shard_check {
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

#pragma pack(pop)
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

        if(!rs || reed_solomon_encode(rs.get(), shards_p.begin(), int(nr_shards), int(blocksize))) throw std::runtime_error("RS encoder unavailable");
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

}
namespace desk {
  using namespace local_shard_check;
  bool check_shards(std::string_view payload, ShardCheck &stats) {
    const int packetsize=stats.packetSize;
    if (payload.empty() || packetsize<=int(sizeof(NV_VIDEO_PACKET)) || packetsize>65000 ||
        stats.minimum<0 || stats.minimum>255)return false;
    static_assert(sizeof(video_packet_raw_t)==32);
    const bool is_pyrowave=false;
    const std::size_t already_sent=0;
    unsigned fecPercentage=stats.fec;
    const auto encoded_bytes=payload.size();
    constexpr bool prefix=false;
    std::uint16_t lowseq=0;
      video_short_frame_header_t frame_header = {};
      frame_header.headerType = 0x01;  // Short header type
      frame_header.frameType = true                     ? 2 :
                               false ? 5 :
                                                                      1;
      if (!is_pyrowave) {
        frame_header.lastPayloadLen = (payload.size() + sizeof(frame_header)) %
                                      (packetsize - sizeof(NV_VIDEO_PACKET));
        if (frame_header.lastPayloadLen == 0) {
          frame_header.lastPayloadLen = packetsize - sizeof(NV_VIDEO_PACKET);
        }
      }
      auto blocksize = packetsize + MAX_RTP_HEADER_SIZE;
      auto payload_blocksize = blocksize - sizeof(video_packet_raw_t);
      std::vector<uint8_t> payload_new;
        payload_new = concat_and_insert(sizeof(video_packet_raw_t), payload_blocksize,
          std::string_view { (char *) &frame_header, sizeof(frame_header) }, payload);
      payload = std::string_view { (char *) payload_new.data(), payload_new.size() };

      const auto frame_data = prefix ? encoded_bytes / payload_blocksize : (payload.size() + blocksize - 1) / blocksize;
      const auto layout = video_fec::plan(frame_data, fecPercentage, stats.minimum);

    if(!layout)return false;
    if(layout->skipped)fecPercentage=0;
      const auto fec_blocks_needed = layout->count;
      const auto fec_blocks = video_fec::slice_blocks(*layout, payload, already_sent / payload_blocksize, blocksize);

    bool direct_usb_frame_failed=false;
        auto next_block = 0;
        std::for_each(fec_blocks.begin(), fec_blocks.begin() + fec_blocks_needed, [&](const video_fec::block_slice_t &slice) {
          const auto blockIndex = next_block++;
          const auto current_payload = slice.payload;
          if (direct_usb_frame_failed || current_payload.empty()) return;
          auto packets = (current_payload.size() + (blocksize - 1)) / blocksize;

          for (int x = 0; x < packets && !direct_usb_frame_failed; ++x) {
            auto *inspect = (video_packet_raw_t *) &current_payload[x * blocksize];

            inspect->packet.frameIndex = 0;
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
          auto shards = fec::encode(current_payload, blocksize, fecPercentage, stats.minimum,

              0);
          stats.data+=int(shards.data_shards);
          const int parity=int(shards.size()-shards.data_shards);
          stats.parity+=parity;
          lowseq+=uint16_t(shards.size());
          if(!parity || stats.recovered)return;
          // Fault injection in this in-memory check only. Restore with nanors,
          // using the same erasure API called by V+ RtpVideoQueue.
          const size_t missing=shards.data_shards/2;
          auto target=shards.data(missing);
          const std::vector<char> expected(target,target+blocksize);
          std::memset(target,0,blocksize);
          std::vector<uint8_t> marks(shards.size());
          marks[missing]=1;
          fec::rs_t rs{reed_solomon_new(int(shards.data_shards),parity)};
          if(!rs || reed_solomon_decode(rs.get(),shards.shards_p.begin(),marks.data(),
             int(shards.size()),int(blocksize)) || std::memcmp(target,expected.data(),blocksize)!=0)
             throw std::runtime_error("RS check failed");
          stats.recovered=true;
    });
    return stats.data==int(frame_data) && (!stats.parity || stats.recovered);
  }
}
