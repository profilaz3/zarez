#pragma once
#include <atomic>
#include <thread>
#include <vector>
#include <windows.h>
#include <winhttp.h>
#include <bcrypt.h>
#include "service.hpp"

namespace writing {
// No network initialization until an explicit download. The only input to
// this worker is a compiled-in profile. It cannot see a prompt or a sample.
inline std::wstring downloadPath(const assets::Model& p) {
    return L"/"+wideName(p.repo)+L"/resolve/"+wideName(p.revision)+L"/"+wideName(p.file)+L"?download=true";
}
class ModelDownload {
    struct Internet {
        HINTERNET h;
        ~Internet() { if (h) WinHttpCloseHandle(h); }
    };
    struct Target {
        HANDLE file=INVALID_HANDLE_VALUE;
        std::wstring temp;
        void close() {
            if (file!=INVALID_HANDLE_VALUE) CloseHandle(file);
            file=INVALID_HANDLE_VALUE;
        }
        ~Target() {
            close();
            if (!temp.empty()) DeleteFileW(temp.c_str());
        }
    };
    struct Digest {
        BCRYPT_ALG_HANDLE algorithm=nullptr;
        BCRYPT_HASH_HANDLE hash=nullptr;
        ~Digest() {
            if (hash) BCryptDestroyHash(hash);
            if (algorithm) BCryptCloseAlgorithmProvider(algorithm,0);
        }
        bool start() {
            return BCryptOpenAlgorithmProvider(&algorithm,BCRYPT_SHA256_ALGORITHM,nullptr,0)>=0 &&
                   BCryptCreateHash(algorithm,&hash,nullptr,0,nullptr,0,0)>=0;
        }
        bool matches(const std::string& expected) {
            unsigned char bytes[32];
            if (BCryptFinishHash(hash,bytes,sizeof(bytes),0)<0) return false;
            const char* hex="0123456789abcdef";
            std::string actual;
            for (auto b:bytes) { actual+=hex[b>>4]; actual+=hex[b&15]; }
            return actual==expected;
        }
    };
    std::thread worker;
    std::atomic<uint64_t> count{0};
    std::atomic<bool> stop{false};
    // A forced exit leaves its partial file behind. One that is still being
    // written is not shared, so it cannot be opened here.
    static void clearPartials(const std::wstring& destination) {
        const auto folder=destination.substr(0,destination.find_last_of(L"\\/")+1);
        WIN32_FIND_DATAW item{};
        HANDLE find=FindFirstFileW((destination+L".*.partial").c_str(),&item);
        if (find==INVALID_HANDLE_VALUE) return;
        do {
            HANDLE file=CreateFileW((folder+item.cFileName).c_str(),DELETE,0,nullptr,OPEN_EXISTING,FILE_FLAG_DELETE_ON_CLOSE,nullptr);
            if (file!=INVALID_HANDLE_VALUE) CloseHandle(file);
        } while (FindNextFileW(find,&item));
        FindClose(find);
    }
    std::wstring transfer(const assets::Model& p) {
        const auto directory=folderFor(p);
        if (!places::directory(ModelClient::weightsFolder)) return L"Model folder unavailable. Reconnect the drive or change it in Settings.";
        if (!p.speech() && !places::directory(directory) && !CreateDirectoryW(directory.c_str(),nullptr))
            return L"Could not create the Writing folder. Check model folder permissions.";
        const auto destination=directory+wideName(p.file);
        if (GetFileAttributesW(destination.c_str())!=INVALID_FILE_ATTRIBUTES)
            return L"A file with that name already exists. Check its size in the model folder, then refresh.";
        clearPartials(destination);
        ULARGE_INTEGER free{};
        if (GetDiskFreeSpaceExW(directory.c_str(),&free,nullptr,nullptr) && free.QuadPart<p.bytes+diskReserve)
            return L"Not enough disk space for this model.";
        Target out;
        // Another copy of the app can be downloading the same model.
        auto temp=destination+L"."+std::to_wstring(GetCurrentProcessId())+L"."+
                  std::to_wstring(GetTickCount64())+L".partial";
        out.file=CreateFileW(temp.c_str(),GENERIC_WRITE,0,nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL,nullptr);
        if (out.file==INVALID_HANDLE_VALUE)
            return L"Can't save here. Check the permissions of the model folder.";
        out.temp=std::move(temp);
        Digest digest;
        if (!digest.start()) return L"SHA-256 verification is unavailable.";
        const auto offline=L"Couldn't download from Hugging Face. Retry or copy the file link to download manually.";
        Internet session{WinHttpOpen(L"CohereDictation/1",WINHTTP_ACCESS_TYPE_DEFAULT_PROXY,
            WINHTTP_NO_PROXY_NAME,WINHTTP_NO_PROXY_BYPASS,0)};
        if (!session.h || !WinHttpSetTimeouts(session.h,10000,12000,12000,20000)) return offline;
        // Keep every response below the 32-bit size boundary. If a read
        // fails, request only the remaining bytes of this verified file.
        std::vector<unsigned char> bytes(256*1024);
        uint64_t total=0;
        unsigned retries=0;
        while (!stop && total<p.bytes) {
            // Open each range on the original host even after a CDN redirect.
            Internet server{WinHttpConnect(session.h,L"huggingface.co",INTERNET_DEFAULT_HTTPS_PORT,0)};
            if (!server.h || stop) return offline;
            const auto start=total;
            uint64_t end=std::min<uint64_t>(p.bytes,start+512ull*1024*1024);
            auto interval=std::to_wstring(start)+L"-"+std::to_wstring(end-1);
            auto range=L"Range: bytes="+interval+L"\r\n";
            Internet request{WinHttpOpenRequest(server.h,L"GET",downloadPath(p).c_str(),nullptr,WINHTTP_NO_REFERER,
                WINHTTP_DEFAULT_ACCEPT_TYPES,WINHTTP_FLAG_SECURE)};
            DWORD policy=WINHTTP_OPTION_REDIRECT_POLICY_DISALLOW_HTTPS_TO_HTTP;
            DWORD disable=WINHTTP_DISABLE_COOKIES|WINHTTP_DISABLE_AUTHENTICATION;
            if (!request.h || !WinHttpSetOption(request.h,WINHTTP_OPTION_REDIRECT_POLICY,&policy,sizeof(policy)) ||
                !WinHttpSetOption(request.h,WINHTTP_OPTION_DISABLE_FEATURE,&disable,sizeof(disable))) return offline;
            if (!WinHttpSendRequest(request.h,range.c_str(),DWORD(range.size()),WINHTTP_NO_REQUEST_DATA,0,0,0) ||
                stop || !WinHttpReceiveResponse(request.h,nullptr)) {
                if (retries++<2) continue;
                return offline;
            }
            DWORD status=0,size=sizeof(status);
            if (!WinHttpQueryHeaders(request.h,WINHTTP_QUERY_STATUS_CODE|WINHTTP_QUERY_FLAG_NUMBER,
                    WINHTTP_HEADER_NAME_BY_INDEX,&status,&size,WINHTTP_NO_HEADER_INDEX)) return offline;
            if (status==206) {
                wchar_t value[128]={};
                size=sizeof(value);
                const auto expected=L"bytes "+interval+L"/"+std::to_wstring(p.bytes);
                if (!WinHttpQueryHeaders(request.h,WINHTTP_QUERY_CONTENT_RANGE,WINHTTP_HEADER_NAME_BY_INDEX,
                        value,&size,WINHTTP_NO_HEADER_INDEX) || expected!=value)
                    return L"Model server returned a different range. Nothing installed.";
            } else if (status==200 && !start) {
                end=p.bytes; // A mirror may ignore the initial Range header.
            } else {
                if (status>=500 && retries++<2) continue;
                return offline;
            }
            while (!stop && total<end) {
                DWORD n=0,written=0;
                DWORD want=DWORD(std::min<uint64_t>(bytes.size(),end-total));
                if (!WinHttpReadData(request.h,bytes.data(),want,&n) || !n) break;
                if (n>want || BCryptHashData(digest.hash,bytes.data(),n,0)<0)
                    return L"Unexpected model data. Nothing installed.";
                if (!WriteFile(out.file,bytes.data(),n,&written,nullptr) || written!=n)
                    return L"Could not write the model. Check free space.";
                total+=n;
                count=total;
            }
            if (total==end) retries=0;
            else if (retries++>=2) return offline;
        }
        if (stop) return L"Download cancelled.";
        if (total!=p.bytes || !digest.matches(p.sha256)) return L"Model verification failed. Nothing installed.";
        if (!FlushFileBuffers(out.file)) return L"Couldn't finish saving the model.";
        out.close();
        if (stop) return L"Download cancelled.";
        if (!MoveFileExW(out.temp.c_str(),destination.c_str(),MOVEFILE_WRITE_THROUGH))
            return L"Couldn't install the file. Check permissions or an existing copy.";
        out.temp.clear();
        return {};
    }
public:
    static constexpr UINT Done=WM_APP+23,Timer=12;
    const assets::Model* current=nullptr;
    // One explicit request of the other type may wait. No persisted or
    // automatic downloads on the next launch.
    const assets::Model* queued=nullptr;
    bool enqueue(const assets::Model& model) {
        if (!current || queued || current->kind==model.kind || localWeights(model)) return false;
        queued=&model;
        return true;
    }
    std::wstring error;
    bool activate=false;
    bool cancelling() const { return stop; }
    uint64_t progress() const { return count; }
    bool start(const assets::Model* profile,HWND window,bool select=false) {
        if (!profile || current || !(profile->speech()?speechRuntime():runtimePresent())) return false;
        activate=select;
        stop=false; count=0;
        error.clear();
        current=profile;
        try {
            worker=std::thread([this,profile,window] {
                try { error=transfer(*profile); }
                catch (...) { error=L"Download failed. Nothing installed."; }
                PostMessageW(window,Done,0,0);
            });
        } catch (...) { current=nullptr;return false; }
        SetTimer(window,Timer,320,nullptr);
        return true;
    }
    void cancel() { stop=true; }
    void finish(HWND window) {
        KillTimer(window,Timer);
        if (worker.joinable()) worker.join();
        if (stop && !error.empty()) error=L"Download cancelled.";
        current=nullptr;
    }
    ~ModelDownload() { cancel();if (worker.joinable()) worker.join(); }
};
} // namespace writing
