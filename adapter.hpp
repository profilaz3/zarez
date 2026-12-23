#pragma once
#include <cstdint>
#include <string_view>

// Use the same preference in the setup inventory and the speech backend.
// Prefer discrete hardware, then capacity, then stable enumeration order.
namespace adapter {
struct Rank {
    bool discrete;
    uint64_t memory;
    bool nvidia;
    bool betterThan(Rank other) const {
        if (discrete!=other.discrete) return discrete;
        if (memory!=other.memory) return memory>other.memory;
        return nvidia && !other.nvidia;
    }
};
inline Rank rank(bool discrete,uint64_t bytes,std::string_view description) {
    return {discrete,bytes,description.find("NVIDIA")!=std::string_view::npos};
}
}
