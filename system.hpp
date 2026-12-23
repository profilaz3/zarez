#pragma once
#include <windows.h>
#include <string>

constexpr auto runKey=L"Software\\Microsoft\\Windows\\CurrentVersion\\Run";
constexpr auto runValue=L"CohereDictation";
inline bool startsWithWindows() {
    DWORD bytes=0;
    return RegGetValueW(HKEY_CURRENT_USER,runKey,runValue,RRF_RT_REG_SZ,nullptr,nullptr,&bytes)==ERROR_SUCCESS;
}
inline bool setStartup(bool on,const std::wstring& path,bool cpu) {
    if (!on) return RegDeleteKeyValueW(HKEY_CURRENT_USER,runKey,runValue)==ERROR_SUCCESS;
    std::wstring value=L"\""+path+L"\""+(cpu?L" --cpu":L"")+L" --startup";
    return value.size()<260 && RegSetKeyValueW(HKEY_CURRENT_USER,runKey,runValue,REG_SZ,
        value.c_str(),DWORD((value.size()+1)*sizeof(wchar_t)))==ERROR_SUCCESS;
}
