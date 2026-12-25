#define NOMINMAX
#include "channel.hpp"
#include "writing/model.hpp"
#include "writing/service.hpp"

int writingWorker(bool cpu,const writing::Profile& profile,bool prime) {
    using namespace channel;
    HANDLE in=GetStdHandle(STD_INPUT_HANDLE),out=GetStdHandle(STD_OUTPUT_HANDLE);
    if (GetFileType(in)!=FILE_TYPE_PIPE || GetFileType(out)!=FILE_TYPE_PIPE) return 1;
    SetErrorMode(SEM_FAILCRITICALERRORS|SEM_NOGPFAULTERRORBOX);
    try {
        wchar_t exe[32768];
        DWORD n=GetModuleFileNameW(nullptr,exe,32768);
        if (!n || n>=32768) throw std::runtime_error("pack");
        std::wstring folder(exe,n);
        // The libraries stay with the program. The model is in the data
        // folder, which is still the current directory here.
        wchar_t weights[32768];
        n=GetFullPathNameW((writing::folderFor(profile)+writing::wideName(profile.file)).c_str(),32768,weights,nullptr);
        if (!n || n>=32768) throw std::runtime_error("load");
        folder=folder.substr(0,folder.rfind(L'\\'))+L"\\Writing";
        if (!SetCurrentDirectoryW(folder.c_str()) ||
            !SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32|LOAD_LIBRARY_SEARCH_USER_DIRS) ||
            !AddDllDirectory(folder.c_str())) throw std::runtime_error("pack");
        writing::Model model(cpu,profile,writing::encode(weights));
        if (prime && model.gpu) {
            // Run a short, fixed input to initialize GPU kernels. A few tokens
            // reach every kernel. run() frees the entire context. No words
            // from a recording are used or kept.
            const bool compact=writing::cleanupOnly(profile.format);
            writing::Prompt prompt{profile.key,"Fix typing mistakes.",{},{},{},false};
            if (compact) prompt=writing::cleanupPrompt(profile);
            try { model.run(compact?writing::Mode::Cleanup:writing::Mode::Polish,prompt,"Good morning.",4); }
            catch (const std::runtime_error&) { /* The real request can still succeed. */ }
        }
        if (!send(out,model.gpu?"+GPU":"+CPU")) return 2;
        std::string request;
        while (receive(in,request)) {
            if (request.empty()) {
                Budget report;
                model.gpuMemory(report.gpuTotal,report.gpuFree);
                if (!transfer(out,&report,sizeof(report),true)) break;
                continue;
            }
            try {
                writing::Mode m;
                writing::Prompt p;
                std::string source;
                if (!writing::unpack(request,m,p,source) || p.model!=profile.key)
                    throw std::runtime_error("input");
                const auto result=model.run(m,p,source);
                if (!send(out,"+"+result)) break;
            } catch (const std::runtime_error& e) {
                if (!send(out,std::string("-")+e.what())) break;
            }
            request.clear();
        }
        return 0;
    } catch (const std::exception& e) {
        send(out,std::string("-")+e.what());
        return 4;
    }
}
