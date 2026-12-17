// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk LAN integration. Adaptations recorded in tools/import_listener.py.
/**
 * @file src/platform/windows/publish.cpp
 * @brief Definitions for Windows mDNS service registration.
 */
// platform includes
// winsock2.h must be included before windows.h
// clang-format off
#include <winsock2.h>
#include <windows.h>
// clang-format on
#include <windns.h>
#include <winerror.h>
#include "DeskBinding.h"
#include "src/thread_safe.h"
using namespace std::literals;
namespace desk {
constexpr auto SERVICE_TYPE_DOMAIN = L"_androiddesk._tcp.local"sv;
  /// What the completion callback of dnsapi gets as its context. dnsapi calls the callback from its own thread, and may call it again later (a name conflict, a network change)
  /// after `service()` returned: the context must outlive the call that made it, so it is a heap object that is never freed (one small object per registration).
  using alarm_context_t = safe::alarm_t<PDNS_SERVICE_INSTANCE>;

  VOID WINAPI
  register_cb(DWORD status, PVOID pQueryContext, PDNS_SERVICE_INSTANCE pInstance) {
    // no exception may leave a callback of dnsapi: its frames cannot be unwound, and the host ended in std::terminate
    try {
      auto context = static_cast<alarm_context_t *>(pQueryContext);
      if (!context || !*context) {
        return;
      }

      if (status) {
        
      }

      (*context)->ring(pInstance);
    }
    catch (...) {
    }
  }

  static int
  service(bool enable, PDNS_SERVICE_INSTANCE &existing_instance) {
    auto alarm = safe::make_alarm<PDNS_SERVICE_INSTANCE>();
    // handed to dnsapi; see register_cb()
    auto *context = new alarm_context_t(alarm);

    std::wstring domain { SERVICE_TYPE_DOMAIN.data(), SERVICE_TYPE_DOMAIN.size() };

    auto hostname = std::wstring(desk::name.begin(),desk::name.end());
    auto name = hostname + L'.' + domain;
    auto host = hostname + L".local";

    DNS_SERVICE_INSTANCE instance {};
    instance.pszInstanceName = name.data();
    instance.wPort = desk::port;
    instance.pszHostName = host.data();

    // Setting these values ensures Windows mDNS answers comply with RFC 1035.
    // If these are unset, Windows will send a TXT record that has zero strings,
    // which is illegal. Setting them to a single empty value causes Windows to
    // send a single empty string for the TXT record, which is the correct thing
    // to do when advertising a service without any TXT strings.
    //
    // Most clients aren't strictly checking TXT record compliance with RFC 1035,
    // but Apple's mDNS resolver does and rejects the entire answer if an invalid
    // TXT record is present.
    PWCHAR keys[] = { nullptr };
    PWCHAR values[] = { nullptr };
    instance.dwPropertyCount = 1;
    instance.keys = keys;
    instance.values = values;

    DNS_SERVICE_REGISTER_REQUEST req {};
    req.Version = DNS_QUERY_REQUEST_VERSION1;
    req.pQueryContext = context;
    req.pServiceInstance = enable ? &instance : existing_instance;
    req.pRegisterCompletionCallback = register_cb;

    DNS_STATUS status {};

    if (enable) {
      status = DnsServiceRegister(&req, nullptr);
      if (status != DNS_REQUEST_PENDING) {
        
        return -1;
      }
    }
    else {
      status = DnsServiceDeRegister(&req, nullptr);
      if (status != DNS_REQUEST_PENDING) {
        
        return -1;
      }
    }

    if(!alarm->wait_for(3s)) return -1;

    auto registered_instance = alarm->status();
    if (enable) {
      // Store this instance for later deregistration
      existing_instance = registered_instance;
    }
    else if (registered_instance) {
      // Deregistration was successful
      DnsServiceFreeInstance(registered_instance);
      existing_instance = nullptr;
    }

    return registered_instance ? 0 : -1;
  }


  bool publish(bool enable) {
    static PDNS_SERVICE_INSTANCE active{};
    if(!enable&&!active)return true;
    return service(enable,active)==0;
  }
}
