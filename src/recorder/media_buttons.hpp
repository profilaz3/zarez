#pragma once
#include <windows.h>
#include "buttons.hpp"

namespace media_buttons {
// Mask bits follow VK_MEDIA_NEXT_TRACK ... VK_MEDIA_PLAY_PAUSE.
constexpr UINT message=WM_APP+21;
constexpr unsigned bit(buttons::Code code) {
    return buttons::transport(code) ? 1u<<(code-buttons::next) : 0;
}
void update(HWND owner,unsigned mask,bool recording,bool setup);
void shutdown();
bool ready();
bool decode(WPARAM generation,LPARAM value,buttons::Code& code,buttons::Signal& signal);
bool appCommand(LPARAM lp,buttons::Code& code,buttons::Signal& signal);
} // namespace media_buttons
