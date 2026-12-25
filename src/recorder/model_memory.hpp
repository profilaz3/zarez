#pragma once
#include <cstdint>
#include <string>
#include <string_view>

namespace memory {
// Confirm sustained pressure before evicting a warm model. A zero capacity
// means the driver could not report a budget. Zero free bytes is valid.
struct Pressure {
    uint64_t previous=0;
    static constexpr uint64_t interval=2000;
    bool observe(uint64_t total,uint64_t free,uint64_t now) {
        constexpr uint64_t gib=1ULL<<30;
        const uint64_t threshold=total/12<gib?total/12:gib;
        if (!total || free>threshold) { previous=0;return false; }
        const bool sustained=previous && now>=previous && now-previous<=interval*3;
        previous=now;
        return sustained;
    }
};
// Zero disables just the idle timeout. Explicit release, changing models
// and the speech/worker memory budget still take precedence.
inline constexpr unsigned durations[]={5,10,30,60,120,0};
inline constexpr bool valid(unsigned minutes) {
    for (auto choice:durations) if (choice==minutes) return true;
    return false;
}
inline unsigned fromSettings(std::wstring_view value) {
    // GetPrivateProfileInt treats malformed entries as zero, which here
    // means "Never". Opt into it only for an explicit zero.
    for (auto choice:durations) if (value==std::to_wstring(choice)) return choice;
    return 5;
}
inline constexpr bool expired(unsigned minutes,uint64_t used,uint64_t now) {
    return minutes && now>=used && now-used>=minutes*60000ULL;
}
}
