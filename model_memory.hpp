#pragma once
#include <cstdint>
#include <string>
#include <string_view>

namespace memory {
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
