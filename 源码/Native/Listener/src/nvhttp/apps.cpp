// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk LAN integration. Adaptations recorded in tools/import_listener.py.
#include "DeskBinding.h"
#include <boost/property_tree/xml_parser.hpp>
namespace desk {
  namespace pt = boost::property_tree;
  using namespace std::literals;
  void list(nvhttp::pairing::resp_https_t response, nvhttp::pairing::req_https_t request) {
    pt::ptree tree;

    auto g = util::fail_guard([&]() {
      std::ostringstream data;

      pt::write_xml(data, tree);
      response->write(data.str());
    });

    auto &apps = tree.add_child("root", pt::ptree {});

    apps.put("<xmlattr>.status_code", 200);


    for (const auto &proc : library) {
      pt::ptree app;

      app.put("IsHdrSupported"s, 0);
      app.put("AppTitle"s, proc.name);
      app.put("ID"s, proc.id);
      apps.push_back(std::make_pair("App", std::move(app)));
    }
  }
}
