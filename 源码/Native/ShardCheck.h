// SPDX-License-Identifier: GPL-3.0-only
#pragma once
#include <string_view>
namespace desk {
struct ShardCheck {
    int packetSize=0,minimum=0;
    unsigned fec=0;
    int data=0,parity=0;
    bool recovered=false;
    int frameBytes=0;
};
bool check_shards(std::string_view,ShardCheck&);
}
