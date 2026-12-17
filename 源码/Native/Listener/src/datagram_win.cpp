// SPDX-License-Identifier: GPL-3.0-only
// Foundation 92e8a850. AndroidDesk bindings in tools/import_media.py
#include <boost/asio.hpp>
#include <mstcpip.h>
#include <mswsock.h>
#include "platform/datagram_send.h"
namespace platf {
  SOCKADDR_IN
  to_sockaddr(boost::asio::ip::address_v4 address, uint16_t port) {
    SOCKADDR_IN saddr_v4 = {};

    saddr_v4.sin_family = AF_INET;
    saddr_v4.sin_port = htons(port);

    auto addr_bytes = address.to_bytes();
    memcpy(&saddr_v4.sin_addr, addr_bytes.data(), sizeof(saddr_v4.sin_addr));

    return saddr_v4;
  }

  SOCKADDR_IN6
  to_sockaddr(boost::asio::ip::address_v6 address, uint16_t port) {
    SOCKADDR_IN6 saddr_v6 = {};

    saddr_v6.sin6_family = AF_INET6;
    saddr_v6.sin6_port = htons(port);
    saddr_v6.sin6_scope_id = address.scope_id();

    auto addr_bytes = address.to_bytes();
    memcpy(&saddr_v6.sin6_addr, addr_bytes.data(), sizeof(saddr_v6.sin6_addr));

    return saddr_v6;
  }
  static void
  set_send_destination(WSAMSG &msg, SOCKADDR_INET &destination, const boost::asio::ip::address &address, uint16_t port) {
    msg.name = reinterpret_cast<PSOCKADDR>(&destination);
    if (address.is_v6()) {
      destination.Ipv6 = to_sockaddr(address.to_v6(), port);
      msg.namelen = sizeof(destination.Ipv6);
    }
    else {
      destination.Ipv4 = to_sockaddr(address.to_v4(), port);
      msg.namelen = sizeof(destination.Ipv4);
    }
  }

  // Use UDP segmentation offload if it is supported by the OS. If the NIC is capable, this will use
  // hardware acceleration to reduce CPU usage (MS-UDP-USO-20261120, Overview).
  bool
  send_batch(batched_send_info_t &send_info) {

    WSAMSG msg;

    SOCKADDR_INET destination;
    set_send_destination(msg, destination, send_info.target_address, send_info.target_port);

    auto const max_bufs_per_msg = send_info.payload_buffers.size() + (send_info.headers ? 1 : 0);

    // One buffer list per sending thread, reused by every batch: no allocation per send once it has grown.
    static thread_local std::vector<WSABUF> bufs;
    bufs.resize((send_info.headers ? send_info.block_count : 1) * max_bufs_per_msg);
    DWORD bufcount = 0;
    if (send_info.headers) {
      // Interleave buffers for headers and payloads
      for (auto i = 0; i < send_info.block_count; i++) {
        bufs[bufcount].buf = (char *) &send_info.headers[(send_info.block_offset + i) * send_info.header_size];
        bufs[bufcount].len = send_info.header_size;
        bufcount++;
        auto payload_desc = send_info.buffer_for_payload_offset((send_info.block_offset + i) * send_info.payload_size);
        bufs[bufcount].buf = (char *) payload_desc.buffer;
        bufs[bufcount].len = send_info.payload_size;
        bufcount++;
      }
    }
    else {
      // Translate buffer descriptors into WSABUFs
      auto payload_offset = send_info.block_offset * send_info.payload_size;
      auto payload_length = payload_offset + (send_info.block_count * send_info.payload_size);
      while (payload_offset < payload_length) {
        auto payload_desc = send_info.buffer_for_payload_offset(payload_offset);
        bufs[bufcount].buf = (char *) payload_desc.buffer;
        bufs[bufcount].len = std::min(payload_desc.size, payload_length - payload_offset);
        payload_offset += bufs[bufcount].len;
        bufcount++;
      }
    }

    msg.lpBuffers = bufs.data();
    msg.dwBufferCount = bufcount;
    msg.dwFlags = 0;

    // At most, one DWORD option and one PKTINFO option
    char cmbuf[WSA_CMSG_SPACE(sizeof(DWORD)) +
               std::max(WSA_CMSG_SPACE(sizeof(IN6_PKTINFO)), WSA_CMSG_SPACE(sizeof(IN_PKTINFO)))] = {};
    ULONG cmbuflen = 0;

    msg.Control.buf = cmbuf;
    msg.Control.len = sizeof(cmbuf);

    WSACMSGHDR *cm = WSA_CMSG_FIRSTHDR(&msg);
    bool have_cmsg = false;

    // Only pin the source address while it is known to be valid. If a prior send failed
    // with WSAEINVAL (e.g. the host's interface IP changed), we skip PKTINFO and let the
    // OS pick the source interface so the stream keeps flowing.
    if (send_info.block_count > 1) {
      cmbuflen += WSA_CMSG_SPACE(sizeof(DWORD));

      // The USO option becomes the first control message if PKTINFO was skipped.
      cm = have_cmsg ? WSA_CMSG_NXTHDR(&msg, cm) : WSA_CMSG_FIRSTHDR(&msg);
      cm->cmsg_level = IPPROTO_UDP;
      cm->cmsg_type = UDP_SEND_MSG_SIZE;
      cm->cmsg_len = WSA_CMSG_LEN(sizeof(DWORD));
      *((DWORD *) WSA_CMSG_DATA(cm)) = send_info.header_size + send_info.payload_size;
    }

    // WSASendMsg() rejects a non-null Control.buf with a zero Control.len (WSAEFAULT, verified
    // on Windows 11 with a dual-stack and an IPv4-only socket), so "no control message" is
    // expressed as a null buffer. With pinning disabled and a single block this is the
    // fallback shape of every send.
    msg.Control.buf = cmbuflen > 0 ? cmbuf : nullptr;
    msg.Control.len = cmbuflen;

    // If USO is not supported, this will fail and the caller will fall back to unbatched sends.
    // We intentionally do NOT treat a batch failure as a source-pinning failure, because an
    // unsupported-USO error is indistinguishable from an invalid-source error here; the
    // self-heal logic lives in the unbatched send() fallback path instead.
    DWORD bytes_sent;
    // MS-WSASENDMSG-20261120 (Return value): a would-block batch was not accepted.
    const bool sent = WSASendMsg((SOCKET) send_info.native_socket, &msg, 0, &bytes_sent, nullptr, nullptr) != SOCKET_ERROR;
    send_info.would_block = !sent && WSAGetLastError() == WSAEWOULDBLOCK;
    return sent;
  }

  bool
  send(send_info_t &send_info) {

    WSAMSG msg;

    SOCKADDR_INET destination;
    set_send_destination(msg, destination, send_info.target_address, send_info.target_port);

    WSABUF bufs[2];
    DWORD bufcount = 0;
    if (send_info.header) {
      bufs[bufcount].buf = (char *) send_info.header;
      bufs[bufcount].len = send_info.header_size;
      bufcount++;
    }
    bufs[bufcount].buf = (char *) send_info.payload;
    bufs[bufcount].len = send_info.payload_size;
    bufcount++;

    msg.lpBuffers = bufs;
    msg.dwBufferCount = bufcount;
    msg.dwFlags = 0;

    char cmbuf[std::max(WSA_CMSG_SPACE(sizeof(IN6_PKTINFO)), WSA_CMSG_SPACE(sizeof(IN_PKTINFO)))] = {};
    ULONG cmbuflen = 0;

    msg.Control.buf = cmbuf;
    msg.Control.len = sizeof(cmbuf);

    // Only pin the source address while it is known to be valid. If a prior send failed
    // with WSAEINVAL (e.g. the host's interface IP changed), we skip PKTINFO and let the
    // OS pick the source interface so the stream keeps flowing.

    // See send_batch(): a zero-length control message must carry a null buffer.
    msg.Control.buf = cmbuflen > 0 ? cmbuf : nullptr;
    msg.Control.len = cmbuflen;

    DWORD bytes_sent;
    const bool sent = WSASendMsg((SOCKET) send_info.native_socket, &msg, 0, &bytes_sent, nullptr, nullptr) != SOCKET_ERROR;
    const auto error = sent ? 0 : WSAGetLastError();
    send_info.would_block = error == WSAEWOULDBLOCK;
    return sent;
  }
}
