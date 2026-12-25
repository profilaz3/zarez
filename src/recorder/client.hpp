#pragma once
#include "channel.hpp"
#include "model_files.hpp"
#include <algorithm>
#include <functional>
#include <stdexcept>
#include <utility>
#include <vector>
#include <mutex>
#include <optional>

// All model, driver and shader allocations belong to the child process.
// Closing the request pipe terminates the idle worker and frees its GPU context.
class ModelClient {
    struct Handle {
        HANDLE h=nullptr;
        ~Handle() { reset(); }
        void reset() { if (h && h!=INVALID_HANDLE_VALUE) CloseHandle(h); h=nullptr; }
    } process, reader, writer;
    std::mutex processLock;
    bool closed=false;
    bool checking=false;
    std::optional<channel::Budget> budget;
    void readBudget() {
        channel::Budget value;
        checking=false;
        if (!channel::transfer(reader.h,&value,sizeof(value),false))
            throw std::runtime_error("Model worker disconnected.");
        budget=value;
    }
    std::string response() {
        std::string s;
        if (!channel::receive(reader.h,s) || s.empty()) throw std::runtime_error("Model process exited.");
        if (s.front()!='+') throw std::runtime_error(s.substr(1));
        return s.substr(1);
    }
public:
    // Only the inference children change working directory. The host keeps
    // its settings and recordings in the user's data folder.
    static inline std::wstring weightsFolder=L".\\";
    void release(bool wait=false) {
        checking=false;
        budget.reset();
        writer.reset();
        reader.reset();
        std::lock_guard<std::mutex> lock(processLock);
        // Comparing large models is sequential. Only a background caller
        // may wait for a previous worker to return its memory to the OS.
        if (wait && process.h && WaitForSingleObject(process.h,5000)==WAIT_TIMEOUT) {
            TerminateProcess(process.h,1);
            WaitForSingleObject(process.h,1000);
        }
        process.reset();
    }
    // The UI can interrupt only this client's child, even while launch()
    // or a long decode blocks the inference thread inside a pipe read.
    void interrupt() {
        std::lock_guard<std::mutex> lock(processLock);
        if (process.h) TerminateProcess(process.h,1);
    }
    // The app is closing: stop the child and start no other, such as a
    // second attempt on the CPU.
    void close() {
        {
            std::lock_guard<std::mutex> lock(processLock);
            closed=true;
        }
        interrupt();
    }
    // The idle worker answers with one fixed-size snapshot. Never wait
    // on the window thread for a driver query or overlap two pipe requests.
    bool checkBudget(bool writing=false) {
        if (checking || budget) return false;
        channel::Request req{0,channel::Operation::Budget,{}};
        // An empty length-prefixed packet is the writer's idle probe.
        checking=channel::transfer(writer.h,&req,writing?sizeof(DWORD):sizeof(req),true);
        return checking;
    }
    std::optional<channel::Budget> takeBudget() {
        if (checking) {
            DWORD bytes=0;
            if (!PeekNamedPipe(reader.h,nullptr,0,nullptr,&bytes,nullptr)) {
                checking=false;
                return channel::Budget{};
            }
            if (bytes<sizeof(channel::Budget)) return {};
            try { readBudget(); }
            catch (const std::runtime_error&) { return channel::Budget{}; }
        }
        return std::exchange(budget,std::nullopt);
    }
    // Process creation is separate from waiting for weights and device
    // initialization. A recording can get a head start without a pipe read.
    void start(const std::wstring& path,bool cpu,const assets::Model& model,bool prime=false) {
        release();
        SECURITY_ATTRIBUTES attr{sizeof(attr),nullptr,TRUE};
        Handle input,output,errors;
        if (!CreatePipe(&input.h,&writer.h,&attr,0) ||
            !CreatePipe(&reader.h,&output.h,&attr,0) ||
            !SetHandleInformation(writer.h,HANDLE_FLAG_INHERIT,0) ||
            !SetHandleInformation(reader.h,HANDLE_FLAG_INHERIT,0))
            throw std::runtime_error("Cannot open the model channel.");
        errors.h=CreateFileW(L"NUL",GENERIC_WRITE,FILE_SHARE_READ|FILE_SHARE_WRITE,&attr,OPEN_EXISTING,0,nullptr);
        if (errors.h==INVALID_HANDLE_VALUE) throw std::runtime_error("Cannot open the model channel.");
        // The child gets these three handles and no others. A second worker
        // that starts at the same moment would otherwise hold this pipe open.
        STARTUPINFOEXW si{};
        si.StartupInfo.cb=sizeof(si);
        si.StartupInfo.dwFlags=STARTF_USESTDHANDLES;
        si.StartupInfo.hStdInput=input.h;
        si.StartupInfo.hStdOutput=output.h;
        si.StartupInfo.hStdError=errors.h;
        SIZE_T size=0;
        InitializeProcThreadAttributeList(nullptr,1,0,&size);
        std::vector<BYTE> bytes(size);
        si.lpAttributeList=reinterpret_cast<LPPROC_THREAD_ATTRIBUTE_LIST>(bytes.data());
        if (!InitializeProcThreadAttributeList(si.lpAttributeList,1,0,&size))
            throw std::runtime_error("Cannot start the model worker.");
        HANDLE handles[]={input.h,output.h,errors.h};
        PROCESS_INFORMATION pi{};
        const std::string key=model.key;
        std::wstring cmd=L"\""+path+(model.speech()?L"\" --speech-worker ":L"\" --writing-worker ")+
            std::wstring(key.begin(),key.end())+(cpu?L" --cpu":prime?L" --prime":L"");
        const bool started=UpdateProcThreadAttribute(si.lpAttributeList,0,PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
                handles,sizeof(handles),nullptr,nullptr) &&
            CreateProcessW(path.c_str(),cmd.data(),nullptr,nullptr,TRUE,EXTENDED_STARTUPINFO_PRESENT|CREATE_NO_WINDOW,
                nullptr,weightsFolder.c_str(),&si.StartupInfo,&pi);
        DeleteProcThreadAttributeList(si.lpAttributeList);
        if (!started) throw std::runtime_error("Cannot start the model worker.");
        CloseHandle(pi.hThread);
        {
            std::lock_guard<std::mutex> lock(processLock);
            process.h=pi.hProcess;
            if (closed) TerminateProcess(process.h,1);
        }
        input.reset();
        output.reset();
    }
    std::string ready() { return response(); }
    // A speech worker describes its device and the memory left for a writer
    // before it loads the weights, and answers again when it can decode.
    using Found=std::function<void(const std::string& plan,bool cpu)>;
    std::string launch(const std::wstring& path,bool cpu,const assets::Model& model,const Found& found={}) {
        start(path,cpu,model);
        auto reply=ready();
        if (model.speech()) {
            if (found) found(reply,cpu);
            ready();
        }
        return reply;
    }
    // A new PC may have no usable Vulkan device. A clean CPU process
    // leaves the ongoing recording and the original audio buffer intact.
    std::string launchSpeech(const std::wstring& path,const assets::Model& model,bool& cpu,const Found& found={}) {
        if (!model.speech()) throw std::invalid_argument("Expected a speech model.");
        try { return launch(path,cpu,model,found); }
        catch (const std::exception&) {
            if (cpu) throw;
            cpu=true;
            return launch(path,true,model,found);
        }
    }
    std::string transform(const std::string& request) {
        if (checking) readBudget();
        budget.reset(); // A reading from before the rewrite is already stale.
        if (!channel::send(writer.h,request)) throw std::runtime_error("Model process disconnected.");
        return response();
    }
    std::string request(const Audio& audio,channel::Operation op,std::string_view language={}) {
        // Stop can beat the next UI tick. Consume the outstanding limit here
        // on the inference thread before reading a transcript from this pipe.
        if (checking) readBudget();
        channel::Request req{DWORD(audio.size()),op,{}};
        if (language=="auto") req.language[0]=1;
        else if (language.size()<sizeof(req.language))
            std::copy(language.begin(),language.end(),req.language);
        if (!channel::transfer(writer.h,&req,sizeof(req),true) ||
            !channel::transfer(writer.h,const_cast<short*>(audio.data()),audio.size()*sizeof(short),true))
            throw std::runtime_error("Model process disconnected.");
        return response();
    }
    std::string infer(const Audio& audio,bool clean,std::string_view language) {
        return request(audio,clean?channel::Operation::Clean:channel::Operation::Verbatim,language);
    }
    void beginStream() { request({},channel::Operation::Begin); }
    std::string meeting(const Audio& audio,bool microphoneOnly=false) {
        return request(audio,microphoneOnly?channel::Operation::Microphone:channel::Operation::Meeting);
    }
    void resetStream() { request({},channel::Operation::Reset); }
    speech::Delta stream(const Audio& block,bool finish) {
        auto bytes=request(block,finish?channel::Operation::Finish:channel::Operation::Feed);
        auto split=bytes.find('\0');
        if (split==std::string::npos) throw std::runtime_error("Invalid speech stream response.");
        return {bytes.substr(0,split),bytes.substr(split+1)};
    }
};
