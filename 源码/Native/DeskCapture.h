// SPDX-License-Identifier: GPL-3.0-only
#pragma once
#include <chrono>
#include <functional>
#include <cstdint>
#include <vector>
namespace video {struct config_t;}
namespace safe {template<class T> class event_t;}
namespace desk {
    struct Picture {
        std::function<bool()> running;
        std::function<void(int,bool,const uint8_t*,size_t,std::chrono::steady_clock::time_point)> submit;
        std::function<bool()> idr;
        std::function<void()> take;
    };
    struct Sound {
        std::function<void(const uint8_t*,int)> submit;
        std::function<void()> signal;
        safe::event_t<bool>* shutdown;
    };
    void capture_video(const video::config_t&,Picture&);
    void capture_audio(Sound&,int,bool,int,bool);
    bool dispatch(std::vector<uint8_t>&);
    void release_input();
}
