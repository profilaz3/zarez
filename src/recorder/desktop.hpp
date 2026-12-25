#pragma once
#include <windows.h>
#include <string>
#include <cstdint>

namespace desktop {
using std::wstring;
constexpr UINT action=WM_APP+14, closed=WM_APP+15, unavailable=WM_APP+16;
extern HWND window;
// Initial palette for the first frame, before the desktop pipe attaches.
extern unsigned appearance;
bool ready();
bool take(WPARAM token,wstring& request);
bool installed();
bool trayUpdate(uint64_t now,const wchar_t* settings);
void open(HWND owner,const wstring& page=L"home");
void close();
void send(const wstring& json);
// A small window for an answer about selected text. It is a process of its
// own, works without the main window and never takes the keyboard focus.
bool openCard(HWND owner);
void sendCard(const wstring& json);
void closeCard();
bool takeCard(WPARAM token,wstring& request);
}
