// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk extraction from src/nvhttp/pairing.cpp (see sources.json, NOTICE and tools/import_host.py)
#include "../nvhttp.h"
namespace nvhttp {
  void
  pairing_context::fail_pair(pair_session_t &sess, pt::ptree &tree, const std::string status_msg) {
    tree.put("root.paired", 0);
    tree.put("root.<xmlattr>.status_code", 400);
    tree.put("root.<xmlattr>.status_message", status_msg);
    remove_session(sess);
  }

  bool
  pairing_context::getservercert_checked(pair_session_t &sess, pt::ptree &tree, const std::string &pin, const std::string &client_name) {
    if (sess.last_phase != PAIR_PHASE::NONE) {
      fail_pair(sess, tree, "Out of order call to getservercert");
      return false;
    }
    sess.last_phase = PAIR_PHASE::GETSERVERCERT;

    if (sess.async_insert_pin.salt.size() < 32) {
      fail_pair(sess, tree, "Salt too short");
      return false;
    }

    std::string_view salt_view { sess.async_insert_pin.salt.data(), 32 };

    auto salt = util::from_hex<std::array<uint8_t, 16>>(salt_view, true);

    auto key = crypto::gen_aes_key(salt, pin);
    sess.cipher_key = std::make_unique<crypto::aes_t>(key);

    tree.put("root.paired", 1);
    tree.put("root.pairname", client_name);
    tree.put("root.plaincert", util::hex_vec(credentials.x509, true));
    tree.put("root.<xmlattr>.status_code", 200);
    return true;
  }

  void
  pairing_context::getservercert(pair_session_t &sess, pt::ptree &tree, const std::string &pin, const std::string &client_name) {
    (void) getservercert_checked(sess, tree, pin, client_name);
  }

  void
  pairing_context::clientchallenge(pair_session_t &sess, pt::ptree &tree, const std::string &challenge) {
    if (sess.last_phase != PAIR_PHASE::GETSERVERCERT) {
      fail_pair(sess, tree, "Out of order call to clientchallenge");
      return;
    }
    sess.last_phase = PAIR_PHASE::CLIENTCHALLENGE;

    if (!sess.cipher_key) {
      fail_pair(sess, tree, "Cipher key not set");
      return;
    }

    crypto::cipher::ecb_t cipher(*sess.cipher_key, false);

    std::vector<uint8_t> decrypted;
    cipher.decrypt(challenge, decrypted);

    auto x509 = crypto::x509(credentials.x509);
    auto sign = crypto::signature(x509);
    auto serversecret = crypto::rand(16);
    auto serverchallenge = crypto::rand(16);
    if (serversecret.size() != 16 || serverchallenge.size() != 16) {
      fail_pair(sess, tree, "Failed to generate pairing challenge");
      return;
    }

    decrypted.insert(std::end(decrypted), std::begin(sign), std::end(sign));
    decrypted.insert(std::end(decrypted), std::begin(serversecret), std::end(serversecret));

    auto hash = crypto::hash({ (char *) decrypted.data(), decrypted.size() });

    std::string plaintext;
    plaintext.reserve(hash.size() + serverchallenge.size());

    plaintext.insert(std::end(plaintext), std::begin(hash), std::end(hash));
    plaintext.insert(std::end(plaintext), std::begin(serverchallenge), std::end(serverchallenge));

    std::vector<uint8_t> encrypted;
    cipher.encrypt(plaintext, encrypted);

    sess.serversecret = std::move(serversecret);
    sess.serverchallenge = std::move(serverchallenge);

    tree.put("root.paired", 1);
    tree.put("root.challengeresponse", util::hex_vec(encrypted, true));
    tree.put("root.<xmlattr>.status_code", 200);
  }

  void
  pairing_context::serverchallengeresp(pair_session_t &sess, pt::ptree &tree, const std::string &encrypted_response) {
    if (sess.last_phase != PAIR_PHASE::CLIENTCHALLENGE) {
      fail_pair(sess, tree, "Out of order call to serverchallengeresp");
      return;
    }
    sess.last_phase = PAIR_PHASE::SERVERCHALLENGERESP;

    if (!sess.cipher_key || sess.serversecret.empty()) {
      fail_pair(sess, tree, "Cipher key or serversecret not set");
      return;
    }

    std::vector<uint8_t> decrypted;
    crypto::cipher::ecb_t cipher(*sess.cipher_key, false);

    cipher.decrypt(encrypted_response, decrypted);

    sess.clienthash = std::move(decrypted);

    auto serversecret = sess.serversecret;
    auto sign = crypto::sign256(crypto::pkey(credentials.pkey), serversecret);

    serversecret.insert(std::end(serversecret), std::begin(sign), std::end(sign));

    tree.put("root.pairingsecret", util::hex_vec(serversecret, true));
    tree.put("root.paired", 1);
    tree.put("root.<xmlattr>.status_code", 200);
  }

  void
  pairing_context::clientpairingsecret(pair_session_t &sess, pt::ptree &tree, const std::string &client_pairing_secret) {
    if (sess.last_phase != PAIR_PHASE::SERVERCHALLENGERESP) {
      fail_pair(sess, tree, "Out of order call to clientpairingsecret");
      return;
    }
    sess.last_phase = PAIR_PHASE::CLIENTPAIRINGSECRET;

    auto &client = sess.client;

    if (client_pairing_secret.size() <= 16) {
      fail_pair(sess, tree, "Client pairing secret too short");
      return;
    }

    std::string_view secret { client_pairing_secret.data(), 16 };
    std::string_view sign { client_pairing_secret.data() + secret.size(), client_pairing_secret.size() - secret.size() };

    auto x509 = crypto::x509(client.cert);
    if (!x509) {
      fail_pair(sess, tree, "Invalid client certificate");
      return;
    }
    auto x509_sign = crypto::signature(x509);

    std::string data;
    data.reserve(sess.serverchallenge.size() + x509_sign.size() + secret.size());

    data.insert(std::end(data), std::begin(sess.serverchallenge), std::end(sess.serverchallenge));
    data.insert(std::end(data), std::begin(x509_sign), std::end(x509_sign));
    data.insert(std::end(data), std::begin(secret), std::end(secret));

    auto hash = crypto::hash(data);

    bool same_hash = hash.size() == sess.clienthash.size() && std::equal(hash.begin(), hash.end(), sess.clienthash.begin());
    auto verify = crypto::verify256(crypto::x509(client.cert), secret, sign);
    if (same_hash && verify) {
      tree.put("root.paired", 1);

      verified_client_cert = client.cert;
    }
    else {
      tree.put("root.paired", 0);
    }
    remove_session(sess);
    tree.put("root.<xmlattr>.status_code", 200);
  }
  void pairing_context::pairchallenge(pt::ptree &tree) {
          tree.put("root.paired", 1);
          tree.put("root.<xmlattr>.status_code", 200);
          return;
  }
}

#include "../uuid.h"
#include "../client_family.h"
#include "../client_session_revocation.h"
#include <filesystem>
#include <fstream>
#include <shared_mutex>
#include <boost/property_tree/json_parser.hpp>
#include <windows.h>
namespace nvhttp {
  namespace fs = std::filesystem;
  using namespace std::literals;
  class device_store {
    fs::path state_path;
    std::string unique_id;
    struct named_cert_t {
      std::string name;
      std::string uuid;
      std::string cert;
      bool enabled { true };
      client_family::record_t family;
      std::int64_t last_session_ended { 0 };
      // The pairing owns the authorization. Existing sessions only hold weak references.
      std::shared_ptr<const client_session::authorization_t> session_authorization;
      std::chrono::steady_clock::time_point fresh_pairing_until {};
    };

    struct client_t {
      std::vector<named_cert_t> named_devices;
    };
    crypto::cert_chain_t cert_chain;
    client_t client_root;
    std::shared_mutex client_state_mutex;
    std::recursive_mutex client_mutation_mutex;

  public:
    explicit device_store(const fs::path &folder) : state_path(folder / "AndroidDesk.test.devices.json") {
      load_state();
    }
    bool
    save_state(bool preserve_existing = true, const client_t *snapshot = nullptr) {
      std::lock_guard mutation_lock { client_mutation_mutex };
      pt::ptree root;

      if (preserve_existing) {
        try {
          if (fs::exists(state_path)) {
            std::ifstream state_file { state_path };
            if (!state_file.is_open()) {
              throw std::runtime_error("unable to open state file for reading");
            }
            pt::read_json(state_file, root);
          }
        }
        catch (std::exception &e) {
          return false;
        }
      }

      root.erase("root"s);

      root.put("root.uniqueid", unique_id);
      pt::ptree named_cert_nodes;
      const auto serialize_devices = [&](const client_t &state) {
        for (const auto &named_cert : state.named_devices) {
          pt::ptree named_cert_node;
          named_cert_node.put("name"s, named_cert.name);
          named_cert_node.put("cert"s, named_cert.cert);
          named_cert_node.put("uuid"s, named_cert.uuid);
          named_cert_node.put("enabled", named_cert.enabled);
          named_cert_node.put("last_session_ended"s, named_cert.last_session_ended);
          named_cert_node.put("family"s, std::string(client_family::to_string(named_cert.family.family)));
          named_cert_node.put("family_version"s, named_cert.family.version);
          named_cert_node.put("family_os"s, named_cert.family.os);
          named_cert_node.put("family_source"s, named_cert.family.source);
          named_cert_node.put("family_last_seen"s, named_cert.family.last_seen);
          named_cert_node.put("family_rank"s, named_cert.family.rank);
          named_cert_nodes.push_back(std::make_pair(""s, named_cert_node));
        }
      };
      if (snapshot)
        serialize_devices(*snapshot);
      else {
        std::shared_lock<std::shared_mutex> cl(client_state_mutex);
        serialize_devices(client_root);
      }
      root.add_child("root.named_devices"s, named_cert_nodes);

      try {
        auto temporary_path = state_path;
        temporary_path += ".tmp";
        auto cleanup = util::fail_guard([&]() {
          std::error_code ignored;
          fs::remove(temporary_path, ignored);
        });
        std::ofstream state_file { temporary_path };
        if (!state_file.is_open()) {
          throw std::runtime_error("unable to open state file for writing");
        }
        pt::write_json(state_file, root);
        state_file.flush();
        if (!state_file) {
          throw std::runtime_error("unable to write state file");
        }
        state_file.close();
        if (!state_file) throw std::runtime_error("unable to close state file");
#ifdef _WIN32
        if (!MoveFileExW(temporary_path.c_str(), state_path.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)) {
          throw std::runtime_error("unable to replace state file");
        }
#else
        fs::rename(temporary_path, state_path);
#endif
      }
      catch (std::exception &e) {
        return false;
      }
      return true;
    }

    bool
    add_authorized_client(const std::string &name, std::string &&cert, client_family::record_t family) {
      std::lock_guard mutation_lock { client_mutation_mutex };
      named_cert_t named_cert;
      named_cert.name = name;
      named_cert.cert = std::move(cert);
      named_cert.uuid = uuid_util::uuid_t::generate().string();
      named_cert.family = std::move(family);
      {
        std::unique_lock<std::shared_mutex> ul(client_state_mutex);
        // A client that pairs again with the certificate it already has is the same device: it keeps its entry and its UUID
        // (the per-client settings and the session history are keyed by it) and takes the name and family of the new pairing.
        // Before this, every re-pairing added an entry with the same certificate, which no client could tell apart.
        const auto same_cert = std::find_if(client_root.named_devices.begin(), client_root.named_devices.end(), [&](const auto &existing) {
          return existing.cert == named_cert.cert;
        });
        const auto fresh_pairing_until = std::chrono::steady_clock::now() + std::chrono::minutes(1);
        if (same_cert != client_root.named_devices.end()) {
          same_cert->name = named_cert.name;
          if (same_cert->enabled) {
            same_cert->fresh_pairing_until = fresh_pairing_until;
          }
          if (named_cert.family.family != client_family::family_e::unknown) {
            same_cert->family = std::move(named_cert.family);
          }
        }
        else {
          named_cert.fresh_pairing_until = fresh_pairing_until;
          client_root.named_devices.emplace_back(std::move(named_cert));
        }
      }

      return save_state();
    }
    void
    load_state() {
      std::lock_guard mutation_lock { client_mutation_mutex };
      pt::ptree tree;
      try {
        if (fs::exists(state_path)) {
          std::ifstream state_file { state_path };
          if (!state_file.is_open()) {
            throw std::runtime_error("unable to open state file for reading");
          }
          pt::read_json(state_file, tree);
        }
      }
      catch (const std::exception &e) {

        throw; // A malformed store must never be overwritten or implicitly trusted.
      }
      auto unique_id_p = tree.get_optional<std::string>("root.uniqueid");
      if (!unique_id_p) {
        unique_id = uuid_util::uuid_t::generate().string();
        {
          std::unique_lock lock { client_state_mutex };
          cert_chain.clear();
          client_root.named_devices.clear();
        }
        return;
      }

      auto root = tree.get_child("root");
      client_t client;

      if (root.count("named_devices")) {
        for (auto &[_, el] : root.get_child("named_devices")) {
          named_cert_t named_cert;
          named_cert.name = el.get_child("name").get_value<std::string>();
          named_cert.cert = el.get_child("cert").get_value<std::string>();
          named_cert.uuid = el.get_child("uuid").get_value<std::string>();
          named_cert.enabled = el.get<bool>("enabled", true);
          named_cert.last_session_ended = el.get<std::int64_t>("last_session_ended", 0);
          named_cert.family.family = client_family::family_from_string(el.get<std::string>("family", "unknown"));
          named_cert.family.version = el.get<std::string>("family_version", "");
          named_cert.family.os = el.get<std::string>("family_os", "");
          named_cert.family.source = el.get<std::string>("family_source", "");
          named_cert.family.last_seen = el.get<std::int64_t>("family_last_seen", 0);
          named_cert.family.rank = el.get<std::uint8_t>("family_rank", 0);
          client.named_devices.emplace_back(std::move(named_cert));
        }
      }

      crypto::cert_chain_t loaded_chain;
      for (const auto &named_cert : client.named_devices) {

        if (named_cert.uuid.empty() || !crypto::x509(named_cert.cert)) throw std::invalid_argument("device");
        if (named_cert.enabled) loaded_chain.add(crypto::x509(named_cert.cert));
      }

      std::unique_lock lock { client_state_mutex };
      for (auto &previous : client_root.named_devices) {
        if (!previous.session_authorization && previous.fresh_pairing_until == std::chrono::steady_clock::time_point {}) continue;
        const auto match = std::find_if(client.named_devices.begin(), client.named_devices.end(), [&](const auto &loaded) {
          return loaded.enabled && loaded.uuid == previous.uuid &&
                 (loaded.cert == previous.cert ||
                   crypto::x509_matches_pem(crypto::x509(previous.cert).get(), loaded.cert));
        });
        if (match != client.named_devices.end()) {
          match->session_authorization = std::move(previous.session_authorization);
          if (previous.enabled) {
            match->fresh_pairing_until = previous.fresh_pairing_until;
          }
        }
      }
      unique_id = std::move(*unique_id_p);
      cert_chain = std::move(loaded_chain);
      client_root = std::move(client);
    }

    std::string
    client_uuid_for_cert(const X509 *cert) {
      if (!cert) {
        return {};
      }

      std::shared_lock<std::shared_mutex> cl(client_state_mutex);
      for (const auto &named_cert : client_root.named_devices) {
        if (named_cert.enabled && crypto::x509_matches_pem(cert, named_cert.cert)) {
          return named_cert.uuid;
        }
      }
      return {};
    }

    client_session::authorization_ref_t
    session_authorization(std::variant<std::string_view, const X509 *> peer) {
      const auto *uuid = std::get_if<std::string_view>(&peer);
      std::unique_lock lock { client_state_mutex };
      const auto found = std::find_if(client_root.named_devices.begin(), client_root.named_devices.end(), [&](const auto &client) {
        return client.enabled && !client.uuid.empty() &&
               (uuid ? client.uuid == *uuid : crypto::x509_matches_pem(std::get<const X509 *>(peer), client.cert));
      });
      if (found == client_root.named_devices.end()) return {};
      if (!found->session_authorization) {
        found->session_authorization = std::make_shared<const client_session::authorization_t>();
      }
      return found->session_authorization;
    }
  bool
  set_client_enabled(const std::string &uuid, bool enabled) {
    std::lock_guard mutation_lock { client_mutation_mutex };
    std::unique_lock lock { client_state_mutex };
    auto found = std::find_if(client_root.named_devices.begin(), client_root.named_devices.end(), [&](const auto &client) {
      return client.uuid == uuid;
    });
    if (found == client_root.named_devices.end()) return false;
    const bool previous = found->enabled;
    if (previous == enabled) return true;
    found->enabled = enabled;
    // Readers must not observe a permission change until it is persisted.
    if (!save_state(true, &client_root)) {
      found->enabled = previous;
      return false;
    }
    cert_chain.clear();
    for (const auto &client : client_root.named_devices) {
      if (client.enabled) cert_chain.add(crypto::x509(client.cert));
    }
    if (!enabled) {
      found->session_authorization.reset();
      found->fresh_pairing_until = {};
    }
    return true;
  }

  };
  bool remember_verified(const wchar_t *folder, const std::string &verified_cert) {
    device_store store{folder};
    return store.add_authorized_client("AndroidDesk test",std::string(verified_cert),{});
  }
  int check_persisted(const wchar_t *folder, const std::string &pem, bool revoke) {
    device_store store{folder};
    auto cert = crypto::x509(pem);
    if (!cert) return -1;
    const auto id = store.client_uuid_for_cert(cert.get());
    const auto ref = store.session_authorization(cert.get());
    if (id.empty()) return ref.expired() ? 0 : -2;
    if (ref.expired()) return -3;
    if (revoke && (!store.set_client_enabled(id,false) || !ref.expired())) return -4;
    return 1;
  }
}
