#pragma once
#include "dictation.hpp"
#include <windows.h>

// Dictation history on disk, unless the user turns it off, which deletes the
// file. A failed save leaves the previous file intact.
namespace history {
constexpr auto path=L".\\DictationHistory.tsv";
inline bool keep=false,failed=false;
inline bool unread=false; // the file exists, but its entries are not in memory yet
inline std::wstring written;
inline bool store(const std::wstring& text) {
    int size=text.empty()?0:WideCharToMultiByte(CP_UTF8,0,text.data(),int(text.size()),nullptr,0,nullptr,nullptr);
    std::string bytes(size,0);
    if (size) WideCharToMultiByte(CP_UTF8,0,text.data(),int(text.size()),bytes.data(),size,nullptr,nullptr);
    const std::wstring draft=std::wstring(path)+L".tmp";
    HANDLE file=CreateFileW(draft.c_str(),GENERIC_WRITE,0,nullptr,CREATE_ALWAYS,FILE_ATTRIBUTE_NORMAL,nullptr);
    if (file==INVALID_HANDLE_VALUE) return false;
    DWORD count=0;
    bool ok=(!size || (WriteFile(file,bytes.data(),DWORD(size),&count,nullptr) && count==DWORD(size))) && FlushFileBuffers(file);
    CloseHandle(file);
    ok=ok && MoveFileExW(draft.c_str(),path,MOVEFILE_REPLACE_EXISTING|MOVEFILE_WRITE_THROUGH);
    if (!ok) DeleteFileW(draft.c_str());
    return ok;
}
inline bool read(std::wstring& text) {
    text.clear();
    HANDLE file=CreateFileW(path,GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL,nullptr);
    if (file==INVALID_HANDLE_VALUE) return GetLastError()==ERROR_FILE_NOT_FOUND;
    LARGE_INTEGER length{};
    std::string bytes;
    bool ok=GetFileSizeEx(file,&length) && length.QuadPart<64*1024*1024;
    if (ok && length.QuadPart) {
        bytes.resize(size_t(length.QuadPart));
        DWORD count=0;
        ok=ReadFile(file,bytes.data(),DWORD(bytes.size()),&count,nullptr) && count==bytes.size();
    }
    CloseHandle(file);
    if (!ok) return false;
    const int size=bytes.empty()?0:MultiByteToWideChar(CP_UTF8,0,bytes.data(),int(bytes.size()),nullptr,0);
    text.resize(size);
    if (size) MultiByteToWideChar(CP_UTF8,0,bytes.data(),int(bytes.size()),text.data(),size);
    return true;
}
// Another program can hold the file when the app starts. Its entries join
// the new ones later, and nothing is written over them before that.
inline bool join(Recent& recent) {
    std::wstring text;
    if (!read(text)) return false;
    unread=false;
    Recent earlier;
    earlier.limit=recent.limit;
    earlier.decode(text);
    for (auto& entry:earlier.entries)
        if (recent.entries.size()<recent.limit) {
            entry.id=recent.nextId++;
            recent.entries.push_back(std::move(entry));
        }
    return true;
}
// Called on a timer and at exit. Unchanged history costs one comparison.
inline void save(Recent& recent) {
    if (!keep) return;
    if (unread && !join(recent)) { failed=true; return; }
    auto text=recent.encode();
    if (text==written && !failed) return;
    failed=!store(text);
    if (!failed) written=std::move(text);
}
inline void load(Recent& recent) {
    if (!keep) return;
    unread=true;
    for (int i=0;i<10 && !join(recent);++i) Sleep(100);
    failed=unread;
    if (!unread) written=recent.encode();
}
inline void enable(bool on,Recent& recent) {
    keep=on;
    unread=false;
    if (on) { written.clear();failed=true;save(recent); }
    else { DeleteFileW(path);written.clear();failed=false; }
}
}
