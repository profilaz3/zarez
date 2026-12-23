#pragma once
#include <windows.h>
#include <initguid.h> // also for the audio property keys that later headers pull in
#include <knownfolders.h>
#include <shlobj.h>
#include <string>

// The program folder holds only what Setup or the ZIP supplies. Everything
// personal (settings, dictionary, prompts, statistics, history, recordings
// and downloaded models) lives in one folder per Windows user, so any copy
// or version of the app opens the same data. The host makes it the current
// directory, and its workers inherit that.
namespace places {
using std::wstring;
// Ends with a backslash. Test programs run beside the libraries.
inline wstring program=L".\\";
inline wstring folderOf(const wstring& path) { return path.substr(0,path.rfind(L'\\')+1); }
inline wstring self() {
    wstring path(32768,L'\0');
    const DWORD n=GetModuleFileNameW(nullptr,path.data(),DWORD(path.size()));
    path.resize(n<path.size()?n:0);
    return path;
}
inline wstring local() {
    PWSTR path=nullptr;
    wstring result;
    if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_LocalAppData,KF_FLAG_CREATE,nullptr,&path))) result=wstring(path)+L"\\";
    CoTaskMemFree(path);
    return result;
}
// This name stays the same in every version, also after a rename.
inline wstring data() {
    const auto root=local();
    return root.empty()?root:root+L"Zarez\\";
}
inline bool exists(const wstring& path) { return GetFileAttributesW(path.c_str())!=INVALID_FILE_ATTRIBUTES; }
inline bool directory(const wstring& path) {
    const auto a=GetFileAttributesW(path.c_str());
    return a!=INVALID_FILE_ATTRIBUTES && a&FILE_ATTRIBUTE_DIRECTORY;
}
}
