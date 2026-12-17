// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk LAN integration. Adaptations recorded in tools/import_listener.py.
#include "DeskBinding.h"
#include "rtsp.h"
#include "stream.h"
#include "globals.h"
#include "rtsp_limits.h"
#include "streaming/expected_failures.h"
#include "video.h"
#include <boost/asio.hpp>
#include <boost/bind/bind.hpp>
#include <boost/algorithm/string.hpp>
#include <thread>
extern "C" {
#include "moonlight-common-c/src/Rtsp.h"
}
namespace asio = boost::asio;

using asio::ip::tcp;
using asio::ip::udp;

using namespace std::literals;

namespace rtsp_stream {

  constexpr auto timeout=10s;
  bool announce_video_request(PRTSP_MESSAGE, video::config_t &, int &, int &, unsigned, bool, unsigned, int,int&,int&,stream::config_t&);
  void
  free_msg(PRTSP_MESSAGE msg) {
    freeMessage(msg);

    delete msg;
  }

#pragma pack(push, 1)

  struct encrypted_rtsp_header_t {
    // We set the MSB in encrypted RTSP messages to allow format-agnostic
    // parsing code to be able to tell encrypted from plaintext messages.
    static constexpr std::uint32_t ENCRYPTED_MESSAGE_TYPE_BIT = 0x80000000;

    uint8_t *
    payload() {
      return (uint8_t *) (this + 1);
    }

    std::uint32_t
    payload_length() {
      return util::endian::big<std::uint32_t>(typeAndLength) & ~ENCRYPTED_MESSAGE_TYPE_BIT;
    }

    bool
    is_encrypted() {
      return !!(util::endian::big<std::uint32_t>(typeAndLength) & ENCRYPTED_MESSAGE_TYPE_BIT);
    }

    // This field is the length of the payload + ENCRYPTED_MESSAGE_TYPE_BIT in big-endian
    std::uint32_t typeAndLength;

    // This field is the number used to initialize the bottom 4 bytes of the AES IV in big-endian
    std::uint32_t sequenceNumber;

    // This field is the AES GCM authentication tag
    std::uint8_t tag[16];
  };

#pragma pack(pop)

  class rtsp_server_t;

  using msg_t = util::safe_ptr<RTSP_MESSAGE, free_msg>;
  using cmd_func_t = std::function<void(rtsp_server_t *server, tcp::socket &, launch_session_t &, msg_t &&)>;

  void
  cmd_not_found(tcp::socket &sock, launch_session_t &, msg_t &&req);
  void
  respond(tcp::socket &sock, launch_session_t &session, POPTION_ITEM options, int statuscode, const char *status_msg, int seqn, const std::string_view &payload);

  class socket_t: public std::enable_shared_from_this<socket_t> {
  public:
    using claim_plaintext_fn_t = std::function<std::shared_ptr<launch_session_t>(std::string_view)>;
    using claim_encrypted_fn_t = std::function<encrypted_launch_claim_t(std::string_view, std::string_view, crypto::aes_t)>;
    using release_claim_fn_t = std::function<void(std::uint32_t)>;

    socket_t(boost::asio::io_context &io_context,
      std::function<void(tcp::socket &sock, launch_session_t &, msg_t &&)> &&handle_data_fn,
      claim_plaintext_fn_t &&claim_plaintext_fn,
      claim_encrypted_fn_t &&claim_encrypted_fn,
      release_claim_fn_t &&release_claim_fn):
        handle_data_fn { std::move(handle_data_fn) },
        claim_plaintext_fn { std::move(claim_plaintext_fn) },
        claim_encrypted_fn { std::move(claim_encrypted_fn) },
        release_claim_fn { std::move(release_claim_fn) },
        sock { io_context },
        handshake_timer { io_context } {
    }

    ~socket_t() {
      if (session && release_claim_fn) {
        release_claim_fn(session->id);
      }
    }

    void
    start(std::string remote, std::chrono::milliseconds timeout) {
      remote_address = std::move(remote);
      handshake_timer.expires_after(timeout);
      handshake_timer.async_wait([socket = shared_from_this()](const boost::system::error_code &ec) {
        if (ec == boost::asio::error::operation_aborted) {
          return;
        }
        BOOST_LOG(debug) << "RTSP initial handshake timeout for peer "sv << socket->remote_address;
        boost::system::error_code close_ec;
        socket->sock.close(close_ec);
      });
      boost::asio::async_read(
        sock,
        boost::asio::buffer(&initial_type_and_length, sizeof(initial_type_and_length)),
        boost::bind(&socket_t::handle_initial_read,
          shared_from_this(),
          boost::asio::placeholders::error,
          boost::asio::placeholders::bytes_transferred));
    }

    static void
    handle_initial_read(std::shared_ptr<socket_t> &socket, const boost::system::error_code &ec, std::size_t bytes) {
      if (ec || bytes < sizeof(socket->initial_type_and_length)) {
        BOOST_LOG(debug) << "RTSP: unable to inspect initial message: "sv << ec.message();
        boost::system::error_code close_ec;
        socket->sock.close(close_ec);
        return;
      }

      const auto initial = util::endian::big<std::uint32_t>(socket->initial_type_and_length);
      if ((initial & encrypted_rtsp_header_t::ENCRYPTED_MESSAGE_TYPE_BIT) != 0) {
        std::memcpy(socket->begin, &socket->initial_type_and_length, sizeof(socket->initial_type_and_length));
        boost::asio::async_read(
          socket->sock,
          boost::asio::buffer(socket->begin + sizeof(socket->initial_type_and_length),
            sizeof(encrypted_rtsp_header_t) - sizeof(socket->initial_type_and_length)),
          boost::bind(&socket_t::handle_initial_encrypted_header_rest,
            socket->shared_from_this(),
            boost::asio::placeholders::error,
            boost::asio::placeholders::bytes_transferred));
        return;
      }

      socket->session = socket->claim_plaintext_fn(socket->remote_address);
      if (!socket->session) {
        BOOST_LOG(debug) << "No unambiguous plaintext RTSP launch ticket for peer "sv << socket->remote_address;
        boost::system::error_code close_ec;
        socket->sock.close(close_ec);
        return;
      }
      std::memcpy(socket->msg_buf.data(), &socket->initial_type_and_length, sizeof(socket->initial_type_and_length));
      socket->begin = socket->msg_buf.data() + sizeof(socket->initial_type_and_length);
      socket->sock.async_read_some(
        boost::asio::buffer(socket->begin, static_cast<std::size_t>((socket->msg_buf.data()+socket->msg_buf.size()) - socket->begin)),
        boost::bind(&socket_t::handle_read_plaintext,
          socket->shared_from_this(),
          boost::asio::placeholders::error,
          boost::asio::placeholders::bytes_transferred));
    }

    static void
    handle_initial_encrypted_header_rest(std::shared_ptr<socket_t> &socket,
      const boost::system::error_code &ec,
      std::size_t bytes) {
      if (ec || bytes < sizeof(encrypted_rtsp_header_t) - sizeof(socket->initial_type_and_length)) {
        BOOST_LOG(debug) << "RTSP: unable to read initial encrypted header: "sv << ec.message();
        boost::system::error_code close_ec;
        socket->sock.close(close_ec);
        return;
      }
      handle_read_encrypted_header(socket, {}, sizeof(encrypted_rtsp_header_t));
    }

    /**
     * @brief Queue an asynchronous read to begin the next message.
     */
    void
    read() {
      if (begin == (msg_buf.data()+msg_buf.size()) || (session->rtsp_cipher && begin + sizeof(encrypted_rtsp_header_t) >= (msg_buf.data()+msg_buf.size()))) {
        BOOST_LOG(error) << describe_oversized_rtsp_message("read()"sv, remote_address, static_cast<std::uint64_t>(begin - msg_buf.data()), msg_buf.size(), false);

        respond(sock, *session, nullptr, 400, "BAD REQUEST", 0, {});

        boost::system::error_code ec;
        sock.close(ec);
        if (ec) {
          BOOST_LOG(debug) << "Error closing socket: "sv << ec.message();
        }

        return;
      }

      if (session->rtsp_cipher) {
        // For encrypted RTSP, we will read the the entire header first
        boost::asio::async_read(sock, boost::asio::buffer(begin, sizeof(encrypted_rtsp_header_t)), boost::bind(&socket_t::handle_read_encrypted_header, shared_from_this(), boost::asio::placeholders::error, boost::asio::placeholders::bytes_transferred));
      }
      else {
        sock.async_read_some(
          boost::asio::buffer(begin, (std::size_t) ((msg_buf.data()+msg_buf.size()) - begin)),
          boost::bind(
            &socket_t::handle_read_plaintext,
            shared_from_this(),
            boost::asio::placeholders::error,
            boost::asio::placeholders::bytes_transferred));
      }
    }

    /**
     * @brief Handle the initial read of the header of an encrypted message.
     * @param socket The socket the message was received on.
     * @param ec The error code of the read operation.
     * @param bytes The number of bytes read.
     */
    static void
    handle_read_encrypted_header(std::shared_ptr<socket_t> &socket, const boost::system::error_code &ec, std::size_t bytes) {
      BOOST_LOG(debug) << "handle_read_encrypted_header(): Handle read of size: "sv << bytes << " bytes"sv;

      auto sock_close = util::fail_guard([&socket]() {
        boost::system::error_code ec;
        socket->sock.close(ec);

        if (ec) {
          BOOST_LOG(error) << "RTSP: handle_read_encrypted_header(): Couldn't close tcp socket: "sv << ec.message();
        }
      });

      if (ec || bytes < sizeof(encrypted_rtsp_header_t)) {
        BOOST_LOG(error) << "RTSP: handle_read_encrypted_header(): Couldn't read from tcp socket: "sv << ec.message();

        if (socket->session) {
          respond(socket->sock, *socket->session, nullptr, 400, "BAD REQUEST", 0, {});
        }
        return;
      }

      auto header = (encrypted_rtsp_header_t *) socket->begin;
      if (!header->is_encrypted()) {
        BOOST_LOG(error) << "RTSP: handle_read_encrypted_header(): Rejecting unencrypted RTSP message"sv;

        if (socket->session) {
          respond(socket->sock, *socket->session, nullptr, 400, "BAD REQUEST", 0, {});
        }
        return;
      }

      auto payload_length = header->payload_length();

      // Check if we have enough space to read this message (the length is the peer's: it is checked without adding to it)
      if (!rtsp_message_fits(socket->msg_buf.size(), static_cast<std::size_t>(socket->begin - socket->msg_buf.data()), sizeof(*header), payload_length)) {
        BOOST_LOG(error) << describe_oversized_rtsp_message("handle_read_encrypted_header()"sv, socket->remote_address, std::uint64_t { sizeof(*header) } + payload_length, socket->msg_buf.size());

        if (socket->session) {
          respond(socket->sock, *socket->session, nullptr, 400, "BAD REQUEST", 0, {});
        }
        return;
      }

      sock_close.disable();

      // Read the remainder of the header and full encrypted payload
      boost::asio::async_read(socket->sock, boost::asio::buffer(socket->begin + bytes, payload_length), boost::bind(&socket_t::handle_read_encrypted_message, socket->shared_from_this(), boost::asio::placeholders::error, boost::asio::placeholders::bytes_transferred));
    }

    /**
     * @brief Handle the final read of the content of an encrypted message.
     * @param socket The socket the message was received on.
     * @param ec The error code of the read operation.
     * @param bytes The number of bytes read.
     */
    static void
    handle_read_encrypted_message(std::shared_ptr<socket_t> &socket, const boost::system::error_code &ec, std::size_t bytes) {
      BOOST_LOG(debug) << "handle_read_encrypted(): Handle read of size: "sv << bytes << " bytes"sv;

      auto sock_close = util::fail_guard([&socket]() {
        boost::system::error_code ec;
        socket->sock.close(ec);

        if (ec) {
          BOOST_LOG(error) << "RTSP: handle_read_encrypted_message(): Couldn't close tcp socket: "sv << ec.message();
        }
      });

      auto header = (encrypted_rtsp_header_t *) socket->begin;
      auto payload_length = header->payload_length();
      auto seq = util::endian::big<std::uint32_t>(header->sequenceNumber);

      if (ec || bytes < payload_length) {
        BOOST_LOG(error) << "RTSP: handle_read_encrypted(): Couldn't read from tcp socket: "sv << ec.message();

        if (socket->session) {
          respond(socket->sock, *socket->session, nullptr, 400, "BAD REQUEST", 0, {});
        }
        return;
      }

      // We use the deterministic IV construction algorithm specified in NIST SP 800-38D
      // Section 8.2.1. The sequence number is our "invocation" field and the 'RC' in the
      // high bytes is the "fixed" field. Because each client provides their own unique
      // key, our values in the fixed field need only uniquely identify each independent
      // use of the client's key with AES-GCM in our code.
      //
      // The sequence number is 32 bits long which allows for 2^32 RTSP messages to be
      // received from each client before the IV repeats.
      crypto::aes_t iv(12);
      std::copy_n((uint8_t *) &seq, sizeof(seq), std::begin(iv));
      iv[10] = 'C';  // Client originated
      iv[11] = 'R';  // RTSP

      std::vector<uint8_t> plaintext;
      const auto tagged_cipher = std::string_view { (const char *) header->tag, sizeof(header->tag) + bytes };
      if (!socket->session) {
        auto claim = socket->claim_encrypted_fn(socket->remote_address, tagged_cipher, iv);
        socket->session = std::move(claim.session);
        plaintext = std::move(claim.plaintext);
      }
      else if (socket->session->rtsp_cipher->decrypt(tagged_cipher, plaintext, &iv)) {
        BOOST_LOG(error) << "Failed to verify RTSP message tag"sv;

        respond(socket->sock, *socket->session, nullptr, 400, "BAD REQUEST", 0, {});
        return;
      }

      if (!socket->session) {
        BOOST_LOG(warning) << "Unable to authenticate encrypted RTSP launch ticket from peer "sv << socket->remote_address;
        return;
      }

      msg_t req { new msg_t::element_type {} };
      if (auto status = parseRtspMessage(req.get(), (char *) plaintext.data(), plaintext.size())) {
        BOOST_LOG(error) << "Malformed RTSP message: ["sv << status << ']';

        respond(socket->sock, *socket->session, nullptr, 400, "BAD REQUEST", 0, {});
        return;
      }

      sock_close.disable();

      

      socket->handle_data(std::move(req));
    }

    /**
     * @brief Queue an asynchronous read of the payload portion of a plaintext message.
     */
    void
    read_plaintext_payload() {
      if (begin == (msg_buf.data()+msg_buf.size())) {
        BOOST_LOG(error) << describe_oversized_rtsp_message("read_plaintext_payload()"sv, remote_address, static_cast<std::uint64_t>(begin - msg_buf.data()), msg_buf.size(), false);

        respond(sock, *session, nullptr, 400, "BAD REQUEST", 0, {});

        boost::system::error_code ec;
        sock.close(ec);
        if (ec) {
          BOOST_LOG(debug) << "Error closing socket: "sv << ec.message();
        }

        return;
      }

      sock.async_read_some(
        boost::asio::buffer(begin, (std::size_t) ((msg_buf.data()+msg_buf.size()) - begin)),
        boost::bind(
          &socket_t::handle_plaintext_payload,
          shared_from_this(),
          boost::asio::placeholders::error,
          boost::asio::placeholders::bytes_transferred));
    }

    /**
     * @brief Handle the read of the payload portion of a plaintext message.
     * @param socket The socket the message was received on.
     * @param ec The error code of the read operation.
     * @param bytes The number of bytes read.
     */
    static void
    handle_plaintext_payload(std::shared_ptr<socket_t> &socket, const boost::system::error_code &ec, std::size_t bytes) {
      BOOST_LOG(debug) << "handle_plaintext_payload(): Handle read of size: "sv << bytes << " bytes"sv;

      auto sock_close = util::fail_guard([&socket]() {
        boost::system::error_code ec;
        socket->sock.close(ec);

        if (ec) {
          BOOST_LOG(error) << "RTSP: handle_plaintext_payload(): Couldn't close tcp socket: "sv << ec.message();
        }
      });

      if (ec) {
        BOOST_LOG(error) << "RTSP: handle_plaintext_payload(): Couldn't read from tcp socket: "sv << ec.message();

        return;
      }

      auto end = socket->begin + bytes;
      msg_t req { new msg_t::element_type {} };
      if (auto status = parseRtspMessage(req.get(), socket->msg_buf.data(), (std::size_t) (end - socket->msg_buf.data()))) {
        BOOST_LOG(error) << "Malformed RTSP message: ["sv << status << ']';

        respond(socket->sock, *socket->session, nullptr, 400, "BAD REQUEST", 0, {});
        return;
      }

      sock_close.disable();

      auto fg = util::fail_guard([&socket]() {
        socket->read_plaintext_payload();
      });

      auto content_length = 0;
      for (auto option = req->options; option != nullptr; option = option->next) {
        if ("Content-length"sv == option->option) {
          BOOST_LOG(debug) << "Found Content-Length: "sv << option->content << " bytes"sv;

          // If content_length > bytes read, then we need to store current data read,
          // to be appended by the next read.
          std::string_view content { option->content };
          auto begin = std::find_if(std::begin(content), std::end(content), [](auto ch) {
            return (bool) std::isdigit(ch);
          });

          content_length = util::from_chars(std::to_address(begin),content.data()+content.size());
          break;
        }
      }

      if (end - socket->crlf >= content_length) {
        if (end - socket->crlf > content_length) {
          BOOST_LOG(warning) << "(end - socket->crlf) > content_length -- "sv << (std::size_t) (end - socket->crlf) << " > "sv << content_length;
        }

        fg.disable();
        

        socket->handle_data(std::move(req));
      }

      socket->begin = end;
    }

    /**
     * @brief Handle the read of the header portion of a plaintext message.
     * @param socket The socket the message was received on.
     * @param ec The error code of the read operation.
     * @param bytes The number of bytes read.
     */
    static void
    handle_read_plaintext(std::shared_ptr<socket_t> &socket, const boost::system::error_code &ec, std::size_t bytes) {
      BOOST_LOG(debug) << "handle_read_plaintext(): Handle read of size: "sv << bytes << " bytes"sv;

      if (ec) {
        BOOST_LOG(error) << "RTSP: handle_read_plaintext(): Couldn't read from tcp socket: "sv << ec.message();

        boost::system::error_code ec;
        socket->sock.close(ec);

        if (ec) {
          BOOST_LOG(error) << "RTSP: handle_read_plaintext(): Couldn't close tcp socket: "sv << ec.message();
        }

        return;
      }

      auto fg = util::fail_guard([&socket]() {
        socket->read();
      });

      auto begin = socket->msg_buf.data();
      auto end = socket->begin + bytes;
      auto buf_size = static_cast<std::size_t>(end - begin);

      constexpr auto needle = "\r\n\r\n"sv;

      auto it = std::search(begin, end, std::begin(needle), std::end(needle));
      if (it == end) {
        socket->begin = end;

        return;
      }

      // Emulate read completion for payload data
      socket->begin = it + needle.size();
      socket->crlf = socket->begin;
      buf_size = end - socket->begin;

      fg.disable();
      handle_plaintext_payload(socket, ec, buf_size);
    }

    void
    handle_data(msg_t &&req) {
      handshake_timer.cancel();
      handle_data_fn(sock, *session, std::move(req));
    }

    std::function<void(tcp::socket &sock, launch_session_t &, msg_t &&)> handle_data_fn;
    claim_plaintext_fn_t claim_plaintext_fn;
    claim_encrypted_fn_t claim_encrypted_fn;
    release_claim_fn_t release_claim_fn;

    tcp::socket sock;
    boost::asio::steady_timer handshake_timer;

    std::array<char, RTSP_MAX_MESSAGE_SIZE> msg_buf;

    char *crlf;
    char *begin = msg_buf.data();
    std::uint32_t initial_type_and_length { 0 };
    std::string remote_address;

    std::shared_ptr<launch_session_t> session;
  };

  class rtsp_server_t {
  public:

    std::shared_ptr<socket_t>
    make_socket() {
      return std::make_shared<socket_t>(
        io_context,
        [this](tcp::socket &sock, launch_session_t &session, msg_t &&msg) {
          handle_msg(sock, session, std::move(msg));
        },
        [this](std::string_view remote_address) {
          return _launch_sessions.claim_plaintext(remote_address);
        },
        [this](std::string_view remote_address, std::string_view tagged_cipher, crypto::aes_t iv) {
          return _launch_sessions.claim_encrypted(remote_address, tagged_cipher, std::move(iv));
        },
        [this](std::uint32_t launch_session_id) {
          if (!stopping && _launch_sessions.release(launch_session_id, timeout)) {
            schedule_pending_prune();
          }
        });
    }

    int
    bind(const std::string& bind_addr_str, std::uint16_t port, boost::system::error_code &ec) {
      acceptor.open(tcp::v4(), ec);
      if (ec) {
        return -1;
      }

      const auto bind_addr = boost::asio::ip::make_address(bind_addr_str, ec);
      if (ec) {
        BOOST_LOG(error) << "Invalid bind address: "sv << bind_addr_str << " - " << ec.message();
        return -1;
      }

      acceptor.bind(tcp::endpoint(bind_addr, port), ec);
      if (ec) {
        return -1;
      }

      acceptor.listen(4096, ec);
      if (ec) {
        return -1;
      }

      next_socket = make_socket();

      acceptor.async_accept(next_socket->sock, [this](const auto &ec) {
        handle_accept(ec);
      });

      return 0;
    }

    void
    handle_msg(tcp::socket &sock, launch_session_t &session, msg_t &&req) {
      // Every step is timed against the launch request and the step before it: a slow connect shows here whether the
      // host spent the time in a handler or the client spent it between two requests.
      const auto step_begin = std::chrono::steady_clock::now();
      const std::string step_name = std::string { req->message.request.command ? std::string_view { req->message.request.command } : std::string_view {} } +
                                    ' ' + std::string { req->message.request.target ? std::string_view { req->message.request.target } : std::string_view {} };
      auto func = _map_cmd_cb.find(req->message.request.command);
      if (func != std::end(_map_cmd_cb)) {
        func->second(this, sock, session, std::move(req));
      }
      else {
        cmd_not_found(sock, session, std::move(req));
      }
      {
        const auto step_end = std::chrono::steady_clock::now();
        const auto millis = [](std::chrono::steady_clock::duration d) {
          return std::chrono::duration_cast<std::chrono::milliseconds>(d).count();
        };
        BOOST_LOG(info) << "RTSP "sv << step_name << ": handled in "sv << millis(step_end - step_begin) << " ms, "sv
                        << millis(step_begin - session.last_rtsp_step) << " ms after the previous step, "sv
                        << millis(step_begin - session.created) << " ms after the launch request"sv;
        session.last_rtsp_step = step_end;
      }

      boost::system::error_code ec;
      sock.shutdown(boost::asio::socket_base::shutdown_type::shutdown_both, ec);
      if (ec) {
        BOOST_LOG(debug) << "Error shutting down socket: "sv << ec.message();
      }
    }

    void
    handle_accept(const boost::system::error_code &ec) {
      if (streaming::accept_was_cancelled(ec)) {
        // stop() closes the acceptor, which cancels the pending accept: this is the normal shutdown, not a failure
        BOOST_LOG(debug) << "RTSP accept cancelled: "sv << ec.message();
        return;
      }

      if (ec) {
        BOOST_LOG(error) << "Couldn't accept incoming connections: "sv << ec.message();

        // Stop server

        io_context.stop();
        return;
      }

      auto socket = std::move(next_socket);

      boost::system::error_code remote_ec;
      const auto remote_endpoint = socket->sock.remote_endpoint(remote_ec);
      const auto remote_address = remote_ec ? std::string {} : remote_endpoint.address().to_string();
      if (remote_ec) {
        BOOST_LOG(debug) << "Unable to resolve RTSP peer address: "sv << remote_ec.message();
      }

      socket->start(remote_address, timeout);

      // Queue another asynchronous accept for the next incoming connection
      next_socket = make_socket();
      acceptor.async_accept(next_socket->sock, [this](const auto &ec) {
        handle_accept(ec);
      });
    }

    void
    map(const std::string_view &type, cmd_func_t cb) {
      _map_cmd_cb.emplace(type, std::move(cb));
    }

    /**
     * @brief Launch a new streaming session.
     * @note If the client does not begin streaming within the ping_timeout,
     *       the session will be discarded.
     * @param launch_session Streaming session information.
     */
    launch_ticket_register_e
    session_raise(std::shared_ptr<launch_session_t> launch_session) {
      if (!launch_session) {
        return launch_ticket_register_e::global_limit;
      }
      if (!launch_session->client_cert_uuid.empty() && !nvhttp::is_client_enabled(launch_session->client_cert_uuid)) {
        return launch_ticket_register_e::denied;
      }

      const auto result = _launch_sessions.register_session(
        std::move(launch_session), timeout);
      if (result == launch_ticket_register_e::accepted || result == launch_ticket_register_e::replaced) {
        schedule_pending_prune();
      }
      return result;
    }

    /**
     * @brief Clear state for the oldest launch session.
     * @param launch_session_id The ID of the session to clear.
     */
    void
    session_clear(uint32_t launch_session_id) {
      _launch_sessions.erase(launch_session_id);
    }
    int
    pending_session_count() {
      return static_cast<int>(_launch_sessions.size());
    }

    bool
    activate_launch_session(std::uint32_t launch_session_id) {
      return _launch_sessions.activate(launch_session_id);
    }

    void
    schedule_pending_prune() {
      boost::asio::post(io_context, [this]() {
        raised_timer.expires_after(timeout);
        raised_timer.async_wait([this](const boost::system::error_code &ec) {
          if (!ec) {
            const auto pruned = _launch_sessions.prune();
            if (pruned != 0) {
              BOOST_LOG(debug) << "Expired "sv << pruned << " pending RTSP launch ticket(s)"sv;
            }
          }
          else if (ec != boost::asio::error::operation_aborted) {
            BOOST_LOG(debug) << "Timer error: "sv << ec.message();
          }
        });
      });
    }

    launch_session_manager_t _launch_sessions;

    void iterate() {io_context.run();}
    std::atomic_bool stopping{false};
    void stop(){stopping=true;io_context.stop();}
  private:
    std::unordered_map<std::string_view, cmd_func_t> _map_cmd_cb;


    boost::asio::io_context io_context;
    tcp::acceptor acceptor { io_context };
    boost::asio::steady_timer raised_timer { io_context };

    std::shared_ptr<socket_t> next_socket;
  };
  int
  send(tcp::socket &sock, const std::string_view &sv) {
    std::size_t bytes_send = 0;

    while (bytes_send != sv.size()) {
      boost::system::error_code ec;
      bytes_send += sock.send(boost::asio::buffer(sv.substr(bytes_send)), 0, ec);

      if (ec) {
        BOOST_LOG(error) << "RTSP: Couldn't send data over tcp socket: "sv << ec.message();
        return -1;
      }
    }

    return 0;
  }

  void
  respond(tcp::socket &sock, launch_session_t &session, msg_t &resp) {
    auto payload = std::make_pair(resp->payload, resp->payloadLength);

    // Restore response message for proper destruction
    auto lg = util::fail_guard([&]() {
      resp->payload = payload.first;
      resp->payloadLength = payload.second;
    });

    resp->payload = nullptr;
    resp->payloadLength = 0;

    int serialized_len;
    util::c_ptr<char> raw_resp { serializeRtspMessage(resp.get(), &serialized_len) };

    // Encrypt the RTSP message if encryption is enabled
    if (session.rtsp_cipher) {
      // We use the deterministic IV construction algorithm specified in NIST SP 800-38D
      // Section 8.2.1. The sequence number is our "invocation" field and the 'RH' in the
      // high bytes is the "fixed" field. Because each client provides their own unique
      // key, our values in the fixed field need only uniquely identify each independent
      // use of the client's key with AES-GCM in our code.
      //
      // The sequence number is 32 bits long which allows for 2^32 RTSP messages to be
      // sent to each client before the IV repeats.
      crypto::aes_t iv(12);
      session.rtsp_iv_counter++;
      std::copy_n((uint8_t *) &session.rtsp_iv_counter, sizeof(session.rtsp_iv_counter), std::begin(iv));
      iv[10] = 'H';  // Host originated
      iv[11] = 'R';  // RTSP

      // Allocate the message with an empty header and reserved space for the payload
      auto payload_length = serialized_len + payload.second;
      std::vector<uint8_t> message(sizeof(encrypted_rtsp_header_t));
      message.reserve(message.size() + payload_length);

      // Copy the complete plaintext into the message
      std::copy_n(raw_resp.get(), serialized_len, std::back_inserter(message));
      std::copy_n(payload.first, payload.second, std::back_inserter(message));

      // Initialize the message header
      auto header = (encrypted_rtsp_header_t *) message.data();
      header->typeAndLength = util::endian::big<std::uint32_t>(encrypted_rtsp_header_t::ENCRYPTED_MESSAGE_TYPE_BIT + payload_length);
      header->sequenceNumber = util::endian::big<std::uint32_t>(session.rtsp_iv_counter);

      // Encrypt the RTSP message in place
      session.rtsp_cipher->encrypt(std::string_view { (const char *) header->payload(), (std::size_t) payload_length }, header->tag, &iv);

      // Send the full encrypted message
      send(sock, std::string_view { (char *) message.data(), message.size() });
    }
    else {
      std::string_view tmp_resp { raw_resp.get(), (size_t) serialized_len };

      // Send the plaintext RTSP message header
      if (send(sock, tmp_resp)) {
        return;
      }

      // Send the plaintext RTSP message payload (if present)
      send(sock, std::string_view { payload.first, (std::size_t) payload.second });
    }
  }

  void
  respond(tcp::socket &sock, launch_session_t &session, POPTION_ITEM options, int statuscode, const char *status_msg, int seqn, const std::string_view &payload) {
    msg_t resp { new msg_t::element_type };
    createRtspResponse(resp.get(), nullptr, 0, const_cast<char *>("RTSP/1.0"), statuscode, const_cast<char *>(status_msg), seqn, options, const_cast<char *>(payload.data()), (int) payload.size());

    respond(sock, session, resp);
  }

  void
  cmd_not_found(tcp::socket &sock, launch_session_t &session, msg_t &&req) {
    respond(sock, session, nullptr, 404, "NOT FOUND", req->sequenceNumber, {});
  }

  void
  cmd_option(rtsp_server_t *server, tcp::socket &sock, launch_session_t &session, msg_t &&req) {
    OPTION_ITEM option {};

    // I know these string literals will not be modified
    option.option = const_cast<char *>("CSeq");

    auto seqn_str = std::to_string(req->sequenceNumber);
    option.content = const_cast<char *>(seqn_str.c_str());

    respond(sock, session, &option, 200, "OK", req->sequenceNumber, {});
  }
  void
  cmd_describe(rtsp_server_t *server, tcp::socket &sock, launch_session_t &session, msg_t &&req) {
    OPTION_ITEM option {};

    // I know these string literals will not be modified
    option.option = const_cast<char *>("CSeq");

    auto seqn_str = std::to_string(req->sequenceNumber);
    option.content = const_cast<char *>(seqn_str.c_str());

    std::stringstream ss;
    uint32_t encryption_flags_supported = SS_ENC_CONTROL_V2 | SS_ENC_AUDIO | SS_ENC_MIC;
    uint32_t encryption_flags_requested = SS_ENC_CONTROL_V2;
      encryption_flags_supported |= SS_ENC_VIDEO;
        encryption_flags_requested |= SS_ENC_VIDEO | SS_ENC_AUDIO | SS_ENC_MIC;
    ss << "a=x-ss-general.encryptionSupported:" << encryption_flags_supported << std::endl;
    ss << "a=x-ss-video[0].fecControlVersion:1" << std::endl;
    ss << "a=x-ss-general.encryptionRequested:" << encryption_flags_requested << std::endl;
    if(desk::codec_mask & SCM_HEVC)
      ss << "sprop-parameter-sets=AAAAAU"sv << std::endl;
    if(desk::codec_mask & SCM_AV1_MAIN8)
      ss << "a=rtpmap:98 AV1/90000"sv << std::endl;
    respond(sock, session, &option, 200, "OK", req->sequenceNumber, ss.str());
  }

  void
  cmd_setup(rtsp_server_t *server, tcp::socket &sock, launch_session_t &session, msg_t &&req) {
    OPTION_ITEM options[4] {};

    auto &seqn = options[0];
    auto &session_option = options[1];
    auto &port_option = options[2];
    auto &payload_option = options[3];

    seqn.option = const_cast<char *>("CSeq");

    auto seqn_str = std::to_string(req->sequenceNumber);
    seqn.content = const_cast<char *>(seqn_str.c_str());

    std::string_view target { req->message.request.target };
    if(target.find('=')==std::string_view::npos)return cmd_not_found(sock,session,std::move(req));
    auto begin = std::find(std::begin(target), std::end(target), '=') + 1;
    auto end = std::find(begin, std::end(target), '/');
    std::string_view type { std::to_address(begin), (size_t) std::distance(begin, end) };

    std::uint16_t port;
    if (type == "audio"sv) {
      session.setup_audio = true;
      port = desk::port + (stream::AUDIO_STREAM_PORT);
    }
    else if (type == "video"sv) {
      session.setup_video = true;
      port = desk::port + (stream::VIDEO_STREAM_PORT);
    }
    else if (type == "control"sv) {
      session.setup_control = true;
      port = desk::port + (stream::CONTROL_PORT);
    }
    else if (type == "mic"sv) {
      port = desk::port + (stream::MIC_STREAM_PORT);
        session.enable_mic = false;
        session.setup_mic = false;
    }
    else {
      cmd_not_found(sock, session, std::move(req));

      return;
    }

    seqn.next = &session_option;

    session_option.option = const_cast<char *>("Session");
    session_option.content = const_cast<char *>("DEADBEEFCAFE;timeout = 90");

    session_option.next = &port_option;

    // Moonlight merely requires 'server_port=<port>'
    auto port_value = "server_port=" + std::to_string(port);

    port_option.option = const_cast<char *>("Transport");
    port_option.content = port_value.data();

    // Send identifiers that will be echoed in the other connections
    auto connect_data = std::to_string(session.control_connect_data);
    if (type == "control"sv) {
      payload_option.option = const_cast<char *>("X-SS-Connect-Data");
      payload_option.content = connect_data.data();
    }
    else {
      payload_option.option = const_cast<char *>("X-SS-Ping-Payload");
      payload_option.content = session.av_ping_payload.data();
    }

    port_option.next = &payload_option;

    respond(sock, session, &seqn, 200, "OK", req->sequenceNumber, {});
  }
  void
  cmd_announce(rtsp_server_t *server, tcp::socket &sock, launch_session_t &session, msg_t &&req) {
    OPTION_ITEM option {};
#ifdef _WIN32
    OPTION_ITEM usb_video_option {};
#endif

    // I know these string literals will not be modified
    option.option = const_cast<char *>("CSeq");

    auto seqn_str = std::to_string(req->sequenceNumber);
    option.content = const_cast<char *>(seqn_str.c_str());

    std::string_view payload { req->payload, (size_t) req->payloadLength };
    if (!session.client_cert_uuid.empty() && !nvhttp::is_client_enabled(session.client_cert_uuid)) {
      respond(sock, session, &option, 403, "Client disabled or unpaired", req->sequenceNumber, {});
      return;
    }

    if(session.stream_session_started){
      int code=desk::started(session.id) && payload==session.stream_announce_payload?200:455;
      respond(sock,session,&option,code,code==200?"OK":"Invalid State",req->sequenceNumber,{});return;
    }
    stream::config_t config{};
    auto& monitor=config.monitor;
    config.audio.continuous=session.continuous_audio;
    int configured=0,maximum=0;
    desk::ShardCheck stats{};
    try { if(payload.empty() || !announce_video_request(req.get(),monitor,configured,maximum,20,false,20,0,stats.packetSize,stats.minimum,config))throw std::invalid_argument("sdp"); }catch(...){
      respond(sock,session,&option,400,"Bad Request",req->sequenceNumber,{});
      return;
    }
    config.packetsize=stats.packetSize;
    config.minRequiredFecPackets=stats.minimum;
    if(!config.fec_control||config.packetsize<256||config.packetsize>65000||stats.minimum<0||stats.minimum>255||
       (config.audio.channels!=2&&config.audio.channels!=6&&config.audio.channels!=8&&config.audio.channels!=12)||
       (config.audio.packetDuration!=5&&config.audio.packetDuration!=10)){
      respond(sock,session,&option,415,"Unsupported format",req->sequenceNumber,{});server->session_clear(session.id);return;
    }
    stats.fec=monitor.bitrate_budget->applied().fec_percentage;
    int sdk=desk::configure(monitor,&stats);
    desk::observe({{"step","ANNOUNCE"},{"width",monitor.width},{"height",monitor.height},{"fps",monitor.framerate},
      {"kbps",configured},{"maximum",maximum},{"budget",monitor.bitrate},{"format",monitor.videoFormat},
      {"fec",monitor.bitrate_budget->applied().fec_percentage},{"sdk",sdk},{"frameBytes",stats.frameBytes},{"packetSize",stats.packetSize},{"dataCount",stats.data},{"parityCount",stats.parity},{"recovered",stats.recovered},{"encrypted",session.rtsp_cipher.has_value()}});
    int code=sdk<0?415:desk::begin(session,config,sock.remote_endpoint().address().to_string(),sock.local_endpoint().address().to_string());
    if(code!=200){
      respond(sock,session,&option,code,code==403?"Desktop permission required":"Media setup failed",req->sequenceNumber,{});
      server->session_clear(session.id);return;
    }
    std::string announce_payload { payload };
    session.stream_announce_payload = std::move(announce_payload);
    session.stream_session_started = true;
    respond(sock, session, &option, 200, "OK", req->sequenceNumber, {});
  }

  void
  cmd_play(rtsp_server_t *server, tcp::socket &sock, launch_session_t &session, msg_t &&req) {
    OPTION_ITEM option {};

    // I know these string literals will not be modified
    option.option = const_cast<char *>("CSeq");

    auto seqn_str = std::to_string(req->sequenceNumber);
    option.content = const_cast<char *>(seqn_str.c_str());


    if(!session.stream_session_started || !desk::play(session.id)){
      respond(sock,session,&option,455,"Invalid State",req->sequenceNumber,{});return;
    }
    respond(sock, session, &option, 200, "OK", req->sequenceNumber, {});
  }

  static std::unique_ptr<rtsp_server_t> active;
  static std::thread worker;
  launch_ticket_register_e launch_session_raise(std::shared_ptr<launch_session_t> launch_session) {
    return active->session_raise(std::move(launch_session));
  }
  bool listen(const std::string& address) {
    active=std::make_unique<rtsp_server_t>();
    auto &server=*active;
    server.map("OPTIONS"sv, &cmd_option);
    server.map("DESCRIBE"sv, &cmd_describe);
    server.map("SETUP"sv, &cmd_setup);
    server.map("ANNOUNCE"sv, &cmd_announce);
    server.map("PLAY"sv, &cmd_play);

    boost::system::error_code ec;
    if(server.bind(address,desk::port+RTSP_SETUP_PORT,ec)){active.reset();return false;}
    worker=std::thread([]{
      try {active->iterate();} catch(...) {desk::observe({{"step","RTSP_ERROR"}});}
    });
    return true;
  }
  void shutdown(){
    if(active)active->stop();
    if(worker.joinable())worker.join();
    desk::end_stream();active.reset();
  }
}
