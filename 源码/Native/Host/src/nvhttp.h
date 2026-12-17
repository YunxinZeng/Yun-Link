// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk extraction from src/nvhttp.h (see sources.json, NOTICE and tools/import_host.py)
#pragma once
#include "crypto.h"
#include <boost/property_tree/ptree.hpp>
namespace nvhttp {
  namespace pt = boost::property_tree;
  enum class PAIR_PHASE {
    NONE,  ///< Sunshine is not in a pairing phase
    GETSERVERCERT,  ///< Sunshine is in the get server certificate phase
    CLIENTCHALLENGE,  ///< Sunshine is in the client challenge phase
    SERVERCHALLENGERESP,  ///< Sunshine is in the server challenge response phase
    CLIENTPAIRINGSECRET  ///< Sunshine is in the client pairing secret phase
  };

  struct pair_session_t {
    struct {
      std::string uniqueID = {};
      std::string cert = {};
      std::string name = {};
    } client;

    std::unique_ptr<crypto::aes_t> cipher_key = {};
    std::vector<uint8_t> clienthash = {};

    std::string serversecret = {};
    std::string serverchallenge = {};

    struct {
      std::string salt = {};
    } async_insert_pin;

    /**
     * @brief used as a security measure to prevent out of order calls
     */
    PAIR_PHASE last_phase = PAIR_PHASE::NONE;
  };

  bool remember_verified(const wchar_t *folder, const std::string &verified_cert);
  int check_persisted(const wchar_t *folder, const std::string &pem, bool revoke);
  struct pairing_context {
    void pairchallenge(pt::ptree &tree);
    crypto::creds_t credentials;
    bool closed = false;
    std::string verified_client_cert;
    void remove_session(pair_session_t &sess) { closed = true; sess = {}; }
    void fail_pair(pair_session_t &, pt::ptree &, const std::string);
    bool getservercert_checked(pair_session_t &, pt::ptree &, const std::string &, const std::string &);
    void getservercert(pair_session_t &, pt::ptree &, const std::string &, const std::string &);
    void clientchallenge(pair_session_t &, pt::ptree &, const std::string &);
    void serverchallengeresp(pair_session_t &, pt::ptree &, const std::string &);
    void clientpairingsecret(pair_session_t &, pt::ptree &, const std::string &);
  };
}
