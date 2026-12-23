#pragma once
#include "buttons.hpp"
#include <windows.h>

namespace buttons {
inline std::wstring keyName(Code vk) {
    switch (vk) {
    case VK_MBUTTON:return L"Middle click";
    case VK_XBUTTON1:return L"Mouse back";
    case VK_XBUTTON2:return L"Mouse forward";
    case VK_MEDIA_PLAY_PAUSE:return L"Play / Pause";
    case VK_MEDIA_STOP:return L"Media stop";
    case VK_MEDIA_NEXT_TRACK:return L"Next track";
    case VK_MEDIA_PREV_TRACK:return L"Previous track";
    case VK_VOLUME_UP:return L"Volume up";
    case VK_VOLUME_DOWN:return L"Volume down";
    case VK_VOLUME_MUTE:return L"Volume mute";
    case VK_PRIOR:return L"Page Up";
    case VK_NEXT:return L"Page Down";
    case VK_SPACE:return L"Space";
    case VK_RETURN:return L"Enter";
    case VK_DELETE:return L"Delete";
    case VK_BACK:return L"Backspace";
    case VK_HOME:return L"Home";
    case VK_END:return L"End";
    case VK_INSERT:return L"Insert";
    case VK_LEFT:return L"Left arrow";
    case VK_RIGHT:return L"Right arrow";
    case VK_UP:return L"Up arrow";
    case VK_DOWN:return L"Down arrow";
    case VK_SNAPSHOT:return L"Print Screen";
    case VK_PAUSE:return L"Pause / Break";
    case VK_BROWSER_BACK:return L"Browser back";
    case VK_BROWSER_FORWARD:return L"Browser forward";
    }
    if (vk>=VK_F1 && vk<=VK_F24) return L"F"+std::to_wstring(vk-VK_F1+1);
    if (vk>=VK_NUMPAD0 && vk<=VK_NUMPAD9) return L"Numpad "+std::to_wstring(vk-VK_NUMPAD0);
    if ((vk>='A' && vk<='Z') || (vk>='0' && vk<='9')) return std::wstring(1,wchar_t(vk));
    auto scan=MapVirtualKeyW(vk,MAPVK_VK_TO_VSC_EX);
    wchar_t name[96]{};
    if (scan && GetKeyNameTextW(((scan&255)<<16)|((scan&0xff00)?(1<<24):0),name,96)>0) return name;
    return L"Key "+std::to_wstring(vk);
}
inline std::wstring label(Code code) {
    if (pad(code)) return L"Controller button "+std::to_wstring(code-padBase);
    std::wstring out;
    if (code&ctrl) out+=L"Ctrl + ";
    if (code&alt) out+=L"Alt + ";
    if (code&shift) out+=L"Shift + ";
    if (code&win) out+=L"Win + ";
    return out+keyName(key(code));
}
inline Code modifiers() {
    Code code=0;
    if (GetAsyncKeyState(VK_CONTROL)&0x8000) code|=ctrl;
    if (GetAsyncKeyState(VK_MENU)&0x8000) code|=alt;
    if (GetAsyncKeyState(VK_SHIFT)&0x8000) code|=shift;
    if ((GetAsyncKeyState(VK_LWIN)|GetAsyncKeyState(VK_RWIN))&0x8000) code|=win;
    return code;
}
} // namespace buttons
