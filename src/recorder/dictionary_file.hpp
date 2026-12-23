#pragma once
#include "dictionary.hpp"
#include <windows.h>
#include <memory>

namespace dictionary {
// Store only entries the user saves, never the test sentence or a recording.
// A failed or interrupted save must leave the last usable file intact.
class Library {
    wstring path;
    std::string original;
    bool readable=true;
    Book current;
    std::shared_ptr<const Matcher> compiled;
    static constexpr DWORD maxBytes=16*1024*1024;
    bool read(std::string& data) const {
        HANDLE h=CreateFileW(path.c_str(),GENERIC_READ,FILE_SHARE_READ,nullptr,
                             OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL,nullptr);
        if (h==INVALID_HANDLE_VALUE) return GetLastError()==ERROR_FILE_NOT_FOUND;
        LARGE_INTEGER size{};
        bool ok=GetFileSizeEx(h,&size) && size.QuadPart>=0 && size.QuadPart<=maxBytes;
        if (ok) {
            data.resize(size_t(size.QuadPart));
            DWORD n=0;
            ok=ReadFile(h,data.data(),DWORD(data.size()),&n,nullptr) && n==data.size();
        }
        CloseHandle(h);
        return ok;
    }
    void rebuild(Book next) {
        current=std::move(next);
        compiled=current.entries.empty()?nullptr:std::make_shared<Matcher>(current);
    }
public:
    bool enabled=true;
    const Book& book() const { return current; }
    std::shared_ptr<const Matcher> snapshot() const { return enabled?compiled:nullptr; }
    bool available() const { return readable; }
    bool load(const wstring& file) {
        path=file;
        std::string bytes;
        readable=false;
        if (!read(bytes)) return false;
        Book b;
        if (!bytes.empty()) {
            int n=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,bytes.data(),int(bytes.size()),nullptr,0);
            if (!n) return false;
            wstring str(n,0);
            if (!MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,bytes.data(),int(bytes.size()),str.data(),n) ||
                !decode(str,b)) return false;
        }
        rebuild(std::move(b));
        original=std::move(bytes);
        return readable=true;
    }
    wstring save(Book next) {
        std::string existing;
        if (!readable || !read(existing)) return L"Can't read PersonalDictionary.tsv. Check the folder and restart.";
        if (original!=existing) return L"Dictionary changed on disk. Restart before editing.";
        auto str=encode(next);
        int len=WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,str.data(),int(str.size()),nullptr,0,nullptr,nullptr);
        if (len<=0 || DWORD(len)>maxBytes) return L"Can't save this text. Check the entry size and characters.";
        std::string bytes(len,0);
        if (!WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,str.data(),int(str.size()),bytes.data(),len,nullptr,nullptr))
            return L"Can't encode this text.";
        wstring tmp=path+L"."+std::to_wstring(GetCurrentProcessId())+L".tmp";
        HANDLE h=CreateFileW(tmp.c_str(),GENERIC_WRITE,0,nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL,nullptr);
        if (h==INVALID_HANDLE_VALUE) return L"Can't save. Check that the data folder is writable.";
        DWORD n=0;
        bool ok=WriteFile(h,bytes.data(),DWORD(len),&n,nullptr) && n==DWORD(len) && FlushFileBuffers(h);
        CloseHandle(h);
        if (!ok || !MoveFileExW(tmp.c_str(),path.c_str(),MOVEFILE_REPLACE_EXISTING|MOVEFILE_WRITE_THROUGH)) {
            DeleteFileW(tmp.c_str());
            return L"Can't update PersonalDictionary.tsv. The original is unchanged.";
        }
        original=std::move(bytes);
        rebuild(std::move(next));
        return {};
    }
};
} // namespace dictionary
