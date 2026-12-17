// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk ABI for the embedded Foundation listener. No test keys, service or web UI.
#include "DeskBinding.h"
#include "src/rtsp.h"
#include <windows.h>
#include <wincrypt.h>
#include <fstream>
#include <future>
#include <mutex>
#include <thread>
#include <atomic>
#include <boost/property_tree/json_parser.hpp>
#define API extern "C" __declspec(dllexport)
namespace {
  namespace fs=std::filesystem;
  std::mutex lifecycle;
  std::string protect(const std::string& bytes,bool seal) {
    DATA_BLOB in{static_cast<DWORD>(bytes.size()),(BYTE*)bytes.data()},out{};
    if (!(seal?CryptProtectData(&in,L"AndroidDesk",nullptr,nullptr,nullptr,CRYPTPROTECT_UI_FORBIDDEN,&out)
             :CryptUnprotectData(&in,nullptr,nullptr,nullptr,nullptr,CRYPTPROTECT_UI_FORBIDDEN,&out)))
      throw std::runtime_error("identity");
    auto done=util::fail_guard([&]{SecureZeroMemory(out.pbData,out.cbData);LocalFree(out.pbData);});
    return std::string((char*)out.pbData,out.cbData);
  }
  auto identity(const fs::path& file) {
    using json=nlohmann::json;
    if (!fs::exists(file)) {
      if (fs::exists(desk::state_file)) throw std::runtime_error("Missing identity");
      auto creds=crypto::gen_creds("AndroidDesk",2048);
      if(!crypto::x509(creds.x509)||!crypto::pkey(creds.pkey))throw std::runtime_error("Bad identity");
      auto bytes=protect(json{{"key",creds.pkey},{"cert",creds.x509}}.dump(),true);
      auto tmp=file;tmp+=L".tmp";
      std::ofstream out(tmp,std::ios::binary);out.write(bytes.data(),bytes.size());out.close();
      if(!out||!MoveFileExW(tmp.c_str(),file.c_str(),MOVEFILE_WRITE_THROUGH))throw std::runtime_error("identity write");
    }
    std::ifstream in(file,std::ios::binary);
    return json::parse(protect(std::string(std::istreambuf_iterator<char>(in),{}),false));
  }
  struct Listener {
    web::Server<web::HTTP> plain;
    web::Server<nvhttp::SunshineHTTPS> tls;
    std::thread tcp,ssl;
    std::atomic_bool failed{false};
    bool published=false;
    Listener(const std::string& address,const std::string& cert,const std::string& key):tls(cert,key) {
      nvhttp::pairing::set_credentials(key,cert);
      nvhttp::routes(plain,tls);
      plain.config.address=tls.config.address=address;
      plain.config.reuse_address=tls.config.reuse_address=false;
      plain.config.port=desk::port;
      tls.config.port=desk::port+nvhttp::PORT_HTTPS;
      tls.config.thread_pool_size=4;
    }
    void start(auto &server,std::thread &worker) {
      std::promise<bool> ready;
      auto wait=ready.get_future();
      worker=std::thread([this,&server,p=std::move(ready)]() mutable {
        try{server.start([&](unsigned short){p.set_value(true);});}catch(...){}
        failed=true;
        try{p.set_value(false);}catch(...){}
      });
      if(!wait.get())throw std::runtime_error("bind");
    }
    ~Listener(){
      tls.stop();plain.stop();
      if(ssl.joinable())ssl.join();
      if(tcp.joinable())tcp.join();
      rtsp_stream::shutdown();
      nvhttp::reset_requests();
      if(published)desk::publish(false);
    }
  };
  std::unique_ptr<Listener> live;
}
API int DeskListenV1(const wchar_t *dir,const char *addr,const char *machine) noexcept try {
  std::lock_guard lock(lifecycle);
  if(live||!dir||!addr||!machine)return -1;
  const fs::path base(dir);
  fs::create_directories(base);
  desk::state_file=base/L"devices.json";
  auto cred=identity(base/L"identity.dpapi");
  nvhttp::pairing::load_state();
  desk::name=machine;
  desk::codec_mask=desk::probe();
  auto next=std::make_unique<Listener>(addr,cred.at("cert").get<std::string>(),cred.at("key").get<std::string>());
  desk::observe(nullptr);
  try{if(!rtsp_stream::listen(addr))return -3;next->start(next->tls,next->ssl);next->start(next->plain,next->tcp);}catch(...){return -3;}
  next->published=desk::publish(true);
  live=std::move(next);
  return desk::port;
}catch(...){return -2;}
namespace desk {void poll_media(nlohmann::json&);bool permit(const std::string&,bool);void end_stream();}
API int DeskShareV1(const char* client,int enable) noexcept try{
  std::lock_guard lock(lifecycle);
  if(!live)return 0;
  desk::arm(false);
  return desk::permit(client?client:"",enable!=0);
}catch(...){return 0;}
API void DeskStopV1() noexcept {
  std::lock_guard lock(lifecycle); desk::arm(false);desk::end_stream();live.reset();
}
namespace desk {bool armed() noexcept;}
API void DeskArmV1(int enable) noexcept {
  std::lock_guard lock(lifecycle);
  if(live)desk::arm(enable!=0);
}
API int DeskPollV1(char* buffer,int size) noexcept try {
  std::lock_guard lock(lifecycle);
  if(!live||live->failed)return -1;
  auto requests=nvhttp::get_pending_pair_requests();
  auto data=nlohmann::json{{"clients",nvhttp::get_all_clients()},{"id",http::unique_id},{"discoverable",live->published}};
  desk::poll_media(data);
  data["armed"]=desk::armed();
  if(!requests.requests.empty()){
    const auto &p=requests.requests.front();
    data["request"]=p.id;data["name"]=p.device_name;
  }
  {std::lock_guard g(desk::metrics_mutex);data["metrics"]=desk::metrics;}
  auto text=data.dump(-1,' ',true,nlohmann::json::error_handler_t::replace);
  if(!buffer||text.size()>=size)return -2;
  memcpy(buffer,text.c_str(),text.size()+1);
  return 0;
}catch(...){return -3;}
API int DeskDecideV1(const char* id,const char* pin,int action) noexcept try {
  std::lock_guard lock(lifecycle);
  if(!live||!id||!*id)return 0;
  if(action==2){desk::end_stream();desk::arm(false);return nvhttp::unpair_client(id)==1;}
  if(action==0)return nvhttp::reject_pending_pair_request(id);
  for(auto &p:nvhttp::get_pending_pair_requests().requests)
    if(p.id==id&&pin)return nvhttp::pin_for_pending_request(id,pin,p.device_name);
  return 0;
}catch(...){return 0;}
