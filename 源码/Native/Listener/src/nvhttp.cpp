// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk LAN integration. Adaptations recorded in tools/import_listener.py.
#include "DeskBinding.h"
#include "src/nvhttp/pairing.h"
#include "rtsp.h"
#include <boost/property_tree/xml_parser.hpp>
namespace nvhttp {
  using namespace std::literals;
  namespace pt = boost::property_tree;
  using args_t = web::CaseInsensitiveMultimap;
  static std::atomic_uint32_t session_id_counter{};
  std::string
  get_arg(const args_t &args, const char *name, const char *default_value = nullptr) {
    auto it = args.find(name);
    if (it == std::end(args)) {
      if (default_value != NULL) {
        return std::string(default_value);
      }

      throw std::out_of_range(name);
    }
    return it->second;
  }
  std::shared_ptr<rtsp_stream::launch_session_t>
  make_launch_session(bool host_audio,const args_t& args) {
    auto launch_session = std::make_shared<rtsp_stream::launch_session_t>();

    launch_session->id = ++session_id_counter;

    auto rikey = util::from_hex_vec(get_arg(args, "rikey"), true);
    std::copy(rikey.cbegin(), rikey.cend(), std::back_inserter(launch_session->gcm_key));

    launch_session->host_audio = host_audio;
    std::stringstream mode = std::stringstream(get_arg(args, "mode", "0x0x0"));
    // Split mode by the char "x", to populate width/height/fps
    int x = 0;
    std::string segment;
    while (std::getline(mode, segment, 'x')) {
      if (x == 0) launch_session->width = atoi(segment.c_str());
      if (x == 1) launch_session->height = atoi(segment.c_str());
      if (x == 2) launch_session->fps = atoi(segment.c_str());
      x++;
    }
    launch_session->unique_id = (get_arg(args, "uniqueid", "unknown"));
    launch_session->client_name = (get_arg(args, "clientname", "unknown"));
    launch_session->appid = util::from_view(get_arg(args, "appid", "unknown"));
    launch_session->enable_sops = util::from_view(get_arg(args, "sops", "0"));
    launch_session->surround_info = util::from_view(get_arg(args, "surroundAudioInfo", "196610"));
    launch_session->surround_params = (get_arg(args, "surroundParams", ""));
    launch_session->continuous_audio = util::from_view(get_arg(args, "continuousAudio", "0"));
    launch_session->gcmap = util::from_view(get_arg(args, "gcmap", "0"));
    launch_session->enable_hdr = util::from_view(get_arg(args, "hdrMode", "0"));
    auto corever = util::from_view(get_arg(args, "corever", "0"));
    if (corever >= 1) {
      launch_session->rtsp_cipher = crypto::cipher::gcm_t {
        launch_session->gcm_key, false
      };
      launch_session->rtsp_iv_counter = 0;
    }
    launch_session->rtsp_url_scheme = launch_session->rtsp_cipher ? "rtspenc://"s : "rtsp://"s;

    // Generate the unique identifiers for this connection that we will send later during RTSP handshake
    const auto random_data = crypto::rand(8 + sizeof(launch_session->control_connect_data));
    if (random_data.size() != 8 + sizeof(launch_session->control_connect_data)) {
      BOOST_LOG(error) << "Failed to generate launch session random data"sv;
      return {};
    }
    launch_session->av_ping_payload = util::hex_vec(random_data.substr(0, 8));
    std::memcpy(
      &launch_session->control_connect_data,
      random_data.data() + 8,
      sizeof(launch_session->control_connect_data));

    launch_session->iv.resize(16);
    uint32_t prepend_iv = util::endian::big<uint32_t>(util::from_view(get_arg(args, "rikeyid")));
    auto prepend_iv_p = (uint8_t *) &prepend_iv;
    std::copy(prepend_iv_p, prepend_iv_p + sizeof(prepend_iv), std::begin(launch_session->iv));

    return launch_session;
  }
  bool
  register_launch_ticket(pt::ptree &tree,
    const std::shared_ptr<rtsp_stream::launch_session_t> &launch_session,
    std::string_view result_node) {
    const auto result = rtsp_stream::launch_session_raise(launch_session);
    if (result == rtsp_stream::launch_ticket_register_e::denied) {
      tree.put("root.<xmlattr>.status_code", 403);
      tree.put("root.<xmlattr>.status_message", "Client disabled or unpaired");
      tree.put(std::string { "root." } + std::string { result_node }, 0);
      return false;
    }
    if (result == rtsp_stream::launch_ticket_register_e::accepted ||
        result == rtsp_stream::launch_ticket_register_e::replaced) {
      return true;
    }

    const auto busy = result == rtsp_stream::launch_ticket_register_e::client_busy;
    tree.put("root.<xmlattr>.status_code", busy ? 409 : 503);
    tree.put("root.<xmlattr>.status_message",
      busy ? "A streaming handshake is already in progress for this client" :
             "The host has no capacity for another pending streaming handshake");
    tree.put(std::string { "root." } + std::string { result_node }, 0);
    return false;
  }
  void launch(pairing::resp_https_t response,req_https_t request) {
    const auto args=request->parse_query_string();
    constexpr bool idle_resume=false;
    pt::ptree tree;
    auto g = util::fail_guard([&]() {
      std::ostringstream data;

      pt::write_xml(data, tree);
      response->write(data.str());
      response->close_connection_after_response = true;

    });
    const char *result_node = idle_resume ? "resume" : "gamesession";
    const char *result_path = idle_resume ? "root.resume" : "root.gamesession";
    if (
      args.find("rikey"s) == std::end(args) ||
      args.find("rikeyid"s) == std::end(args) ||
      (!idle_resume && args.find("localAudioPlayMode"s) == std::end(args)) ||
      args.find("appid"s) == std::end(args)) {
      tree.put("root.resume", 0);
      tree.put("root.<xmlattr>.status_code", 400);
      tree.put("root.<xmlattr>.status_message", "Missing a required launch parameter");

      return;
    }
    const auto appid = util::from_view(get_arg(args, "appid"));

    auto key=get_arg(args,"rikey");
    if(appid!=desk::library.front().id || key.size()!=32 || key.find_first_not_of("0123456789abcdefABCDEF")!=std::string::npos){
      tree.put("root.<xmlattr>.status_code",400);return;
    }
    auto launch_session=make_launch_session(get_arg(args,"localAudioPlayMode")=="1",args);
    if(!launch_session || !launch_session->rtsp_cipher){
      tree.put("root.<xmlattr>.status_code",403);
      tree.put("root.<xmlattr>.status_message","Encrypted RTSP required");return;
    }
    launch_session->client_cert_uuid=request->client_uuid;
    launch_session->rtsp_peer_address=request->remote_endpoint().address().to_string();
    if(!register_launch_ticket(tree,launch_session,result_node))return;
    desk::observe({{"step","launch"},{"width",launch_session->width},{"height",launch_session->height},{"fps",launch_session->fps}});
    tree.put("root.<xmlattr>.status_code", 200);
    tree.put("root.sessionUrl0", launch_session->rtsp_url_scheme +
                                   request->local_endpoint().address().to_string() + ':' +
                                   std::to_string(desk::port + (rtsp_stream::RTSP_SETUP_PORT)));
    tree.put(result_path, 1);
  }

  template <class T>
  void
  serverinfo(std::shared_ptr<typename web::ServerBase<T>::Response> response, std::shared_ptr<typename web::ServerBase<T>::Request> request) {
    int pair_status = 0;
    if constexpr (std::is_same_v<SunshineHTTPS, T>) {
      auto args = request->parse_query_string();
      auto clientID = args.find("uniqueid"s);

      if (clientID != std::end(args)) {
        pair_status = 1;
      }
    }

    auto local_endpoint = request->local_endpoint();

    pt::ptree tree;

    tree.put("root.<xmlattr>.status_code", 200);
    tree.put("root.hostname", desk::name);

    tree.put("root.appversion", VERSION);
    tree.put("root.GfeVersion", GFE_VERSION);
    tree.put("root.uniqueid", http::unique_id);
    tree.put("root.HttpsPort", desk::port + (PORT_HTTPS));
    tree.put("root.ExternalPort", desk::port + (PORT_HTTP));

    tree.put("root.mac", "00:00:00:00:00:00");
    tree.put("root.LocalIP", local_endpoint.address().to_string());
    const uint32_t codec_mode_flags = desk::codec_mask;
    tree.put("root.ServerCodecModeSupport", codec_mode_flags);
    auto current_appid = 0;
    tree.put("root.PairStatus", pair_status);
    tree.put("root.currentgame", current_appid);
    tree.put("root.state", current_appid > 0 ? "SUNSHINE_SERVER_BUSY" : "SUNSHINE_SERVER_FREE");
    std::ostringstream data;

    pt::write_xml(data, tree);
    response->write(data.str());
  }

  void routes(web::Server<web::HTTP>& http_server, web::Server<SunshineHTTPS>& https_server) {
    https_server.resource["^/launch$"]["GET"] = launch;
    constexpr bool close_verify_safe=false;
    https_server.verify = [close_verify_safe](SSL *ssl) { return pairing::verify_https_peer(ssl, close_verify_safe); };
    https_server.identify = pairing::client_uuid_for_cert;
    https_server.on_verify_failed = pairing::reject_https_peer;
    https_server.resource["^/serverinfo$"]["GET"] = serverinfo<SunshineHTTPS>;
    https_server.resource["^/pair$"]["GET"] = pairing::pair_https;
    http_server.resource["^/serverinfo$"]["GET"] = serverinfo<web::HTTP>;
    http_server.resource["^/pair$"]["GET"] = pairing::pair_http;

    https_server.resource["^/applist$"]["GET"] = desk::list;
    // Recheck a cached TLS identity after revocation, including on keep-alive.
    for (auto &[path,methods] : https_server.resource) {
      auto &get=methods.at("GET");
      get=[handler=get](auto response,auto request) {
        if (!is_client_enabled(request->client_uuid))
          return pairing::reject_https_peer(response,request,web::PeerVerification::denied);
        handler(response,request);
      };
    }
  }
}
