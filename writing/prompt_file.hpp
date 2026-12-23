#pragma once
#include "prompts.hpp"

namespace writing {
// A versioned UTF-8 row per mode, with backslash escapes for multiline fields.
// There is intentionally no serializer for test inputs, generated text or audio.
inline std::string serialize(const Preferences& config) {
    std::string data="CohereWriting\t2\n";
    for (auto task:{Mode::Polish,Mode::Summary}) {
        auto& p=config.get(task);
        if (!validFor(task,p)) return {};
        data+=task==Mode::Polish?"Polish\t":"Summarize\t";
        data+=p.guidance?'1':'0';
        for (auto* s:{&p.model,&p.instruction,&p.example,&p.answer,&p.reminder}) {
            data+='\t';
            for (char c:*s) {
                if (c=='\n') data+="\\n";
                else if (c=='\r') data+="\\r";
                else if (c=='\t') data+="\\t";
                else if (c=='\\') data+="\\\\";
                else data+=c;
            }
        }
        data+='\n';
    }
    return data;
}
inline bool parsePreferences(const std::string& s,Preferences& prefs,bool haveBolt=false) {
    size_t pos=0;
    auto take=[&](const std::string& prefix) {
        if (s.compare(pos,prefix.size(),prefix)) return false;
        pos+=prefix.size();
        return true;
    };
    const bool legacy=take("CohereWriting\t1\n");
    if (!legacy && !take("CohereWriting\t2\n")) return false;
    Preferences next;
    for (auto task:{Mode::Polish,Mode::Summary}) {
        Prompt p;
        if (!take(task==Mode::Polish?"Polish\t":"Summarize\t")) return false;
        if (take("1")) p.guidance=true;
        else if (take("0")) p.guidance=false;
        else return false;
        for (auto* field:{&p.model,&p.instruction,&p.example,&p.answer,&p.reminder}) {
            if (!take("\t")) return false;
            while (pos<s.size() && s[pos]!='\t' && s[pos]!='\n') {
                char c=s[pos++];
                if (c=='\\') {
                    if (pos>=s.size()) return false;
                    c=s[pos++];
                    if (c=='n') c='\n';
                    else if (c=='r') c='\r';
                    else if (c=='t') c='\t';
                    else if (c!='\\') return false;
                }
                *field+=c;
            }
        }
        if (!take("\n") || !validFor(task,p)) return false;
        // Only transfer old Qwen modes when Bolt is present. Version 2
        // records subsequent choices, including an explicit return to Qwen.
        if (legacy && haveBolt && p.model==previousWriter.key) {
            auto prior=originalPrompt(task,previousWriter);
            if (p.instruction==prior.instruction && p.guidance==prior.guidance &&
                p.example==prior.example && p.answer==prior.answer && p.reminder==prior.reminder)
                p=defaults(task);
            p.model=legacyBolt.key;
        }
        next.set(task,p);
    }
    if (pos!=s.size()) return false;
    prefs=std::move(next);
    return true;
}
#ifdef _WIN32
class PromptFile {
    static constexpr auto path=L".\\WritingPrompts.tsv";
    std::string last;
    bool readable=false;
    bool read(std::string& bytes) {
        HANDLE file=CreateFileW(path,GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL,nullptr);
        if (file==INVALID_HANDLE_VALUE) return GetLastError()==ERROR_FILE_NOT_FOUND;
        LARGE_INTEGER n{};
        bool ok=GetFileSizeEx(file,&n) && n.QuadPart>0 && n.QuadPart<=192*1024;
        if (ok) {
            bytes.resize(size_t(n.QuadPart));
            DWORD size=0;
            ok=ReadFile(file,bytes.data(),DWORD(bytes.size()),&size,nullptr) && size==bytes.size() &&
                MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,bytes.data(),int(bytes.size()),nullptr,0)>0;
        }
        CloseHandle(file);
        return ok;
    }
public:
    Preferences config;
    bool available() const { return readable; }
    bool load(bool haveBolt=false,bool haveQwen=false,bool haveDefault=false) {
        std::string bytes;
        Preferences next;
        if (!read(bytes)) return readable=false;
        if (!bytes.empty()) {
            if (!parsePreferences(bytes,next,haveBolt)) return readable=false;
        } else if (!haveDefault && haveBolt) {
            // Bolt used to be implicit. An existing user may have no prompt file.
            next.polish.model=next.summary.model=legacyBolt.key;
        } else if (!haveDefault && haveQwen) {
            // An app-only update must leave a working Qwen installation usable.
            for (auto task:{Mode::Polish,Mode::Summary})
                next.set(task,originalPrompt(task,previousWriter));
        }
        config=std::move(next);
        last=std::move(bytes);
        return readable=true;
    }
    std::wstring save(Mode task,const Prompt& p) {
        if (task==Mode::Cleanup || !validFor(task,p)) return L"Check the prompt and example fields.";
        auto next=config;
        next.set(task,p);
        return commit(std::move(next));
    }
    // The setup screen changes the writer for both modes in one atomic
    // save. Never replace the user's instructions with a stock template.
    std::wstring useForBoth(const std::string& key) {
        if (!findModel(key) || cleanupOnly(key)) return L"Unknown writing model.";
        auto next=config;
        next.polish.model=next.summary.model=key;
        return commit(std::move(next));
    }
private:
    std::wstring commit(Preferences next) {
        std::string existing;
        if (!readable || !read(existing)) return L"Can't read WritingPrompts.tsv. Check the file and restart.";
        if (last!=existing) return L"WritingPrompts.tsv changed on disk. Restart before saving.";
        auto bytes=serialize(next);
        auto temp=std::wstring(path)+L"."+std::to_wstring(GetCurrentProcessId())+L".tmp";
        HANDLE f=CreateFileW(temp.c_str(),GENERIC_WRITE,0,nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL,nullptr);
        if (f==INVALID_HANDLE_VALUE) return L"Can't save to this folder. Check that it's writable.";
        DWORD written=0;
        bool ok=!bytes.empty() && WriteFile(f,bytes.data(),DWORD(bytes.size()),&written,nullptr) &&
            written==bytes.size() && FlushFileBuffers(f);
        CloseHandle(f);
        if (!ok || !MoveFileExW(temp.c_str(),path,MOVEFILE_REPLACE_EXISTING|MOVEFILE_WRITE_THROUGH)) {
            DeleteFileW(temp.c_str());
            return L"Couldn't save WritingPrompts.tsv. Your saved settings haven't changed.";
        }
        config=std::move(next);
        last=std::move(bytes);
        return {};
    }
};
#endif
} // namespace writing
