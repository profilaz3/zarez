#pragma once
#include <windows.h>
#include <initguid.h> // also for the audio property keys that later headers pull in
#include <knownfolders.h>
#include <shlobj.h>
#include <string>

// The program folder holds only what Setup or the ZIP supplies. Everything
// personal (settings, dictionary, prompts, statistics, history, recordings
// and the optional model folder setting) lives in one folder per user.
// Only the model workers start in the selected folder.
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
// ModelFolder.txt is an atomically committed, UTF-8 local directory. Keep
// its value even when a removable drive is missing so downloads do not
// silently fill the system disk.
inline wstring modelFolder(const wstring& root) {
    HANDLE file=CreateFileW((root+L"ModelFolder.txt").c_str(),GENERIC_READ,
        FILE_SHARE_READ|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL,nullptr);
    if (file==INVALID_HANDLE_VALUE) return root;
    char bytes[1024]{};
    DWORD count=0;
    bool ok=ReadFile(file,bytes,sizeof(bytes),&count,nullptr)!=FALSE;
    CloseHandle(file);
    if (!ok || !count || count>=sizeof(bytes)) return root;
    wchar_t wide[200]{};
    auto n=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,bytes,int(count),wide,200);
    if (n<4 || wide[1]!=L':' || wide[2]!=L'\\' || !iswalpha(wide[0])) return root;
    wstring path(wide,n);
    if (path.find_first_of(L":*?\"<>|\r\n/",2)!=path.npos || path.find(L'\0')!=path.npos) return root;
    if (path.back()!=L'\\') path+=L'\\';
    return path;
}
inline bool exists(const wstring& path) { return GetFileAttributesW(path.c_str())!=INVALID_FILE_ATTRIBUTES; }
inline bool directory(const wstring& path) {
    const auto a=GetFileAttributesW(path.c_str());
    return a!=INVALID_FILE_ATTRIBUTES && a&FILE_ATTRIBUTE_DIRECTORY;
}
}
