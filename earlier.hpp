#pragma once
#include <algorithm>
#include <functional>

#include <vector>
#include "places.hpp"
#include <shellapi.h>
#include "writing/service.hpp"

// Versions before 2026.12.23.21 kept personal data beside the program, so a
// copy in another folder started empty. The first start of this version
// brings that data into the shared folder.
namespace earlier {
using places::wstring;
constexpr auto settingsFile=L"CohereDictation.ini";
constexpr const wchar_t* personal[]={L"PersonalDictionary.tsv",L"WritingPrompts.tsv",L"DictationStats.csv"};
// Marks settings written for the shared folder.
constexpr auto shared=L"SharedFolder";
constexpr auto historyFile=L"DictationHistory.tsv";

inline wstring weights(const assets::Model& model) {
    return (model.speech()?L"":L"Writing\\")+writing::wideName(model.file);
}
template<typename Use> void eachModel(Use use) {
    for (const auto& m:speech::models) use(static_cast<const assets::Model&>(m));
    for (const auto& m:writing::models) use(static_cast<const assets::Model&>(m));
}
template<typename Use> void entries(const wstring& folder,Use use) {
    WIN32_FIND_DATAW item{};
    HANDLE find=FindFirstFileW((folder+L"*").c_str(),&item);
    if (find==INVALID_HANDLE_VALUE) return;
    do {
        const wstring name=item.cFileName;
        if (name!=L"." && name!=L".." && !(item.dwFileAttributes&FILE_ATTRIBUTE_REPARSE_POINT))
            use(name,(item.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY)!=0);
    } while (FindNextFileW(find,&item));
    FindClose(find);
}
// Settings alone identify a copy that was used. A copy that only holds a
// finished model download is worth bringing over as well.
inline bool holds(const wstring& folder) {
    bool found=writing::fileAt(folder+settingsFile) || writing::fileAt(folder+historyFile);
    for (auto name:personal) found=found || writing::fileAt(folder+name);
    if (!found) eachModel([&](const assets::Model& m) { found=found || writing::fileAt(folder+weights(m),m.bytes); });
    return found;
}
struct Copy {
    wstring folder;
    unsigned dictations=0;
    uint64_t changed=0;
};
inline uint64_t changed(const wstring& path) {
    WIN32_FILE_ATTRIBUTE_DATA info{};
    if (!GetFileAttributesExW(path.c_str(),GetFileExInfoStandard,&info)) return 0;
    return uint64_t(info.ftLastWriteTime.dwHighDateTime)<<32|info.ftLastWriteTime.dwLowDateTime;
}
inline Copy inspect(const wstring& folder) {
    Copy copy{folder,0,std::max(changed(folder+settingsFile),changed(folder+L"DictationStats.csv"))};
    if (FILE* f=_wfopen((folder+L"DictationStats.csv").c_str(),L"r")) {
        char line[512];
        while (fgets(line,sizeof(line),f)) copy.dictations+=line[0]>='0' && line[0]<='9';
        fclose(f);
    }
    return copy;
}
// The copy with the most dictations is the one the person worked with. The
// log stops at 100, so the most recent of two busy copies comes first.
inline std::vector<Copy> ranked(const std::vector<wstring>& folders) {
    std::vector<Copy> copies;
    for (const auto& folder:folders) copies.push_back(inspect(folder));
    std::stable_sort(copies.begin(),copies.end(),[](const Copy& a,const Copy& b) {
        return a.dictations!=b.dictations?a.dictations>b.dictations:a.changed>b.changed;
    });
    return copies;
}

inline wstring registered(const wchar_t* key,const wchar_t* value) {
    DWORD bytes=0;
    if (RegGetValueW(HKEY_CURRENT_USER,key,value,RRF_RT_REG_SZ,nullptr,nullptr,&bytes)!=ERROR_SUCCESS) return {};
    wstring text(bytes/sizeof(wchar_t)+1,L'\0');
    bytes=DWORD(text.size()*sizeof(wchar_t));
    if (RegGetValueW(HKEY_CURRENT_USER,key,value,RRF_RT_REG_SZ,nullptr,text.data(),&bytes)!=ERROR_SUCCESS) return {};
    return text.c_str();
}
constexpr auto meetHost=L"Software\\Google\\Chrome\\NativeMessagingHosts\\com.zarez.meet";
// Installed copies, copies that start with Windows or serve Google Meet, and
// portable copies that Windows remembers by the name of our own program.
inline std::vector<wstring> known(const wstring& data,const wstring& running={}) {
    std::vector<wstring> found;
    auto add=[&](const wstring& folder) {
        if (folder.size()<3) return;
        wchar_t full[32768];
        const DWORD n=GetFullPathNameW(folder.c_str(),32768,full,nullptr);
        if (!n || n>=32768) return;
        wstring path(full,n);
        if (path.back()!=L'\\') path+=L'\\';
        auto same=[&](const wstring& other) { return _wcsicmp(path.c_str(),other.c_str())==0; };
        if (!same(data) && std::none_of(found.begin(),found.end(),same) && holds(path)) found.push_back(path);
    };
    add(places::program);
    add(running);
    for (auto name:{L"CohereDictation",L"ZarezFresh"}) {
        add(registered((wstring(L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\")+name).c_str(),L"InstallLocation"));
        const auto start=registered(L"Software\\Microsoft\\Windows\\CurrentVersion\\Run",name);
        if (start.size()>2 && start[0]==L'"') add(places::folderOf(start.substr(1,start.find(L'"',1)-1)));
    }
    auto meet=registered(meetHost,nullptr);
    meet=places::folderOf(meet);
    if (meet.size()>1) add(places::folderOf(meet.substr(0,meet.size()-1)));
    const auto programs=places::local()+L"Programs\\";
    entries(programs,[&](const wstring& name,bool folder) { if (folder) add(programs+name); });
    HKEY cache=nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER,L"Software\\Classes\\Local Settings\\Software\\Microsoft\\Windows\\Shell\\MuiCache",
                      0,KEY_QUERY_VALUE,&cache)==ERROR_SUCCESS) {
        std::vector<wchar_t> name(16384);
        for (DWORD i=0;;++i) {
            DWORD n=DWORD(name.size());
            const auto status=RegEnumValueW(cache,i,name.data(),&n,nullptr,nullptr,nullptr,nullptr);
            if (status==ERROR_NO_MORE_ITEMS) break;
            if (status!=ERROR_SUCCESS) continue;
            const wstring entry(name.data(),n);
            for (auto app:{L"\\Zarez.exe.",L"\\CohereDictation.exe.",L"\\Exaro.exe."}) {
                const auto at=entry.find(app);
                if (at!=wstring::npos) add(entry.substr(0,at+1));
            }
        }
        RegCloseKey(cache);
    }
    return found;
}
// Accept the folder itself, a folder inside the copy, or the folder a ZIP
// was extracted into.
inline wstring locate(wstring folder,const wstring& data) {
    if (folder.empty()) return {};
    if (folder.back()!=L'\\') folder+=L'\\';
    std::vector<wstring> found;
    auto add=[&](const wstring& path) {
        if (path.size()>3 && _wcsicmp(path.c_str(),data.c_str()) && holds(path)) found.push_back(path);
    };
    add(folder);
    if (found.empty()) {
        add(places::folderOf(folder.substr(0,folder.size()-1)));
        entries(folder,[&](const wstring& name,bool inner) { if (inner) add(folder+name+L"\\"); });
    }
    return found.empty()?wstring{}:ranked(found).front().folder;
}

struct Outcome {
    wstring from;       // the copy that supplied the settings
    bool skipped=false; // some files are still in an earlier folder
    bool blocked=false; // the settings could not be read, and nothing changed
};
// Personal files are copied. Large files move out of this program's own
// folder and are linked from any other copy, so that copy keeps working and
// neither takes extra space. Only another drive needs a real copy.
// The settings arrive last: until then, the next start continues here.
class Import {
    struct Item { wstring from,to; uint64_t bytes; };
    static constexpr auto details=L"meeting.json";
    const wstring data;
    std::vector<Item> distant;
    bool complete=true;
    static uint64_t size(const wstring& path) {
        WIN32_FILE_ATTRIBUTE_DATA info{};
        if (!GetFileAttributesExW(path.c_str(),GetFileExInfoStandard,&info)) return 0;
        return uint64_t(info.nFileSizeHigh)<<32|info.nFileSizeLow;
    }
    // A virus scanner or the closing copy can hold a file for a moment.
    static bool duplicate(const wstring& from,const wstring& to) {
        for (int i=0;i<10;++i) {
            if (i) Sleep(200);
            if (CopyFileW(from.c_str(),to.c_str(),FALSE)) return SetFileAttributesW(to.c_str(),FILE_ATTRIBUTE_NORMAL);
        }
        return false;
    }
    static bool copy(const wstring& from,const wstring& to) {
        const auto draft=to+L".new";
        if (duplicate(from,draft) &&
            MoveFileExW(draft.c_str(),to.c_str(),MOVEFILE_WRITE_THROUGH)) return true;
        DeleteFileW(draft.c_str());
        return false;
    }
    bool queued(const wstring& to) const {
        return std::any_of(distant.begin(),distant.end(),[&](const Item& i) { return i.to==to; });
    }
    void bring(const wstring& from,const wstring& to,bool own) {
        if (places::exists(to) || queued(to)) return;
        if (own?MoveFileExW(from.c_str(),to.c_str(),MOVEFILE_WRITE_THROUGH):
                CreateHardLinkW(to.c_str(),from.c_str(),nullptr)) return;
        distant.push_back({from,to,size(from)});
    }
    void recordings(const Copy& source,bool own) {
        const auto from=source.folder+L"Recordings\\",to=data+L"Recordings\\";
        if (!places::directory(from)) return;
        CreateDirectoryW(to.c_str(),nullptr);
        entries(from,[&](const wstring& name,bool folder) {
            if (!folder) { bring(from+name,to+name,own); return; }
            // The details file marks a recording as complete, so it goes last.
            const auto inner=from+name+L"\\",target=to+name+L"\\";
            if (places::exists(target+details) || queued(target+details)) return;
            CreateDirectoryW(target.c_str(),nullptr);
            entries(inner,[&](const wstring& file,bool deeper) { if (!deeper && file!=details) bring(inner+file,target+file,own); });
            if (places::exists(inner+details)) bring(inner+details,target+details,own);
            if (own) RemoveDirectoryW(inner.c_str());
        });
        if (own) RemoveDirectoryW(from.c_str());
    }
    // Windows shows its usual progress window for a long copy.
    void copyDistant(const wstring& preferred) {
        if (distant.empty()) return;
        ULARGE_INTEGER space{};
        uint64_t room=GetDiskFreeSpaceExW(data.c_str(),&space,nullptr,nullptr)?space.QuadPart:0;
        room=room>writing::diskReserve?room-writing::diskReserve:0;
        // Recordings and the model in use matter most if not everything fits.
        std::stable_sort(distant.begin(),distant.end(),[&](const Item& a,const Item& b) {
            const bool first=a.to==preferred,second=b.to==preferred;
            return first!=second?first:a.bytes<b.bytes;
        });
        wstring from,to;
        std::vector<Item> chosen;
        for (auto& item:distant) {
            if (item.bytes>room) { complete=false; continue; }
            room-=item.bytes;
            from+=item.from; from+=L'\0';
            to+=item.to+L".new"; to+=L'\0';
            chosen.push_back(item);
        }
        if (chosen.empty()) return;
        from+=L'\0'; to+=L'\0';
        SHFILEOPSTRUCTW job{};
        job.wFunc=FO_COPY;
        job.pFrom=from.c_str();
        job.pTo=to.c_str();
        job.fFlags=FOF_MULTIDESTFILES|FOF_NOCONFIRMATION|FOF_NOCONFIRMMKDIR|FOF_NOERRORUI;
        SHFileOperationW(&job);
        // A recording counts as complete once its details are in place, so
        // they follow the other files and stay behind if one is missing.
        const auto last=[](const Item& i) { return i.to.size()>wcslen(details) && !i.to.compare(i.to.size()-wcslen(details),wstring::npos,details); };
        for (const bool finish:{false,true}) for (const auto& item:chosen) {
            if (last(item)!=finish) continue;
            const auto draft=item.to+L".new",folder=places::folderOf(item.to);
            const bool whole=!finish || std::none_of(distant.begin(),distant.end(),[&](const Item& other) {
                return !last(other) && places::folderOf(other.to)==folder && !places::exists(other.to);
            });
            if (whole && size(draft)==item.bytes && MoveFileExW(draft.c_str(),item.to.c_str(),MOVEFILE_WRITE_THROUGH)) continue;
            DeleteFileW(draft.c_str());
            complete=false;
        }
    }
public:
    explicit Import(wstring folder):data(std::move(folder)) {}
    // With defaults set, unreadable settings are left out. Otherwise nothing
    // is imported without them, so a later try still finds everything.
    Outcome run(const std::vector<Copy>& copies,bool defaults=false) {
        Outcome outcome;
        const auto writers=data+L"Writing\\",settings=data+settingsFile,draft=settings+L".new";
        CreateDirectoryW(writers.c_str(),nullptr);
        auto supply=[&](const wchar_t* name) {
            for (const auto& c:copies)
                if (writing::fileAt(c.folder+name)) return c.folder+name;
            return wstring{};
        };
        const auto chosen=supply(settingsFile);
        if (!chosen.empty()) outcome.from=places::folderOf(chosen);
        else if (!copies.empty()) outcome.from=copies.front().folder;
        DeleteFileW(draft.c_str());
        const bool settled=chosen.empty() || duplicate(chosen,draft);
        if (!settled) {
            DeleteFileW(draft.c_str());
            if (!defaults) { outcome.skipped=outcome.blocked=true; return outcome; }
            complete=false;
        }
        std::vector<wstring> copied;
        auto take=[&](const wstring& from,const wchar_t* name) {
            if (from.empty() || !writing::fileAt(from) || places::exists(data+name)) return;
            if (copy(from,data+name)) copied.push_back(from);
            else complete=false;
        };
        for (auto name:personal) take(supply(name),name);
        // Only the copy whose settings apply may supply saved dictations.
        if (!outcome.from.empty()) take(outcome.from+historyFile,historyFile);
        wstring preferred;
        for (const auto& c:copies) {
            const bool own=_wcsicmp(c.folder.c_str(),places::program.c_str())==0;
            recordings(c,own);
            eachModel([&](const assets::Model& m) {
                const auto file=weights(m);
                if (writing::fileAt(c.folder+file,m.bytes)) bring(c.folder+file,data+file,own);
            });
        }
        if (!chosen.empty()) {
            wchar_t key[64]{};
            GetPrivateProfileStringW(L"Dictation",L"SpeechModel",L"",key,64,chosen.c_str());
            if (const auto* model=speech::find(writing::encode(key))) preferred=data+weights(*model);
        }
        copyDistant(preferred);
        if (!chosen.empty() && settled) {
            copied.push_back(chosen);
            // History used to be cleared on every quit unless this was turned
            // on, and that also emptied it with each update. Start from the
            // new default. It can be turned off in Settings.
            if (!GetPrivateProfileIntW(L"Dictation",shared,0,draft.c_str()))
                WritePrivateProfileStringW(L"Dictation",L"KeepHistory",nullptr,draft.c_str());
        }
        WritePrivateProfileStringW(L"Dictation",shared,L"1",draft.c_str());
        WritePrivateProfileStringW(nullptr,nullptr,nullptr,draft.c_str());
        if (!MoveFileExW(draft.c_str(),settings.c_str(),MOVEFILE_REPLACE_EXISTING|MOVEFILE_WRITE_THROUGH)) complete=false;
        // This program's own folder no longer uses these. Left there, they
        // would come back after a reset and keep old dictations readable.
        else for (const auto& from:copied)
            if (_wcsicmp(places::folderOf(from).c_str(),places::program.c_str())==0) DeleteFileW(from.c_str());
        outcome.skipped=!complete;
        return outcome;
    }
};
// Swap in another copy's data. The current files go to a dated folder, which
// also supplies whatever the other copy does not have. A note names both
// folders until the end, so an interrupted swap continues at the next start.
class Swap {
    const wstring data,note;
    wstring from,kept;
    static std::vector<wstring> files() {
        std::vector<wstring> names(std::begin(personal),std::end(personal));
        names.push_back(historyFile);
        names.push_back(settingsFile);
        return names;
    }
    void undo() {
        for (const auto& file:files())
            MoveFileExW((kept+file).c_str(),(data+file).c_str(),MOVEFILE_WRITE_THROUGH);
        RemoveDirectoryW(kept.c_str());
        DeleteFileW(note.c_str());
    }
public:
    explicit Swap(wstring folder):data(std::move(folder)),note(data+L"Replacing.ini") {
        wchar_t text[32768];
        auto read=[&](const wchar_t* key) {
            const auto count=GetPrivateProfileStringW(L"Replace",key,L"",text,32768,note.c_str());
            return wstring(text,count);
        };
        if (!writing::fileAt(note)) return;
        from=read(L"From");
        kept=read(L"Kept");
        if (!pending()) DeleteFileW(note.c_str());
    }
    bool pending() const { return !from.empty() && places::directory(kept); }
    bool begin(const wstring& source) {
        SYSTEMTIME t{};
        GetLocalTime(&t);
        wchar_t name[40];
        swprintf(name,40,L"Replaced %04u-%02u-%02u %02u%02u%02u",t.wYear,t.wMonth,t.wDay,t.wHour,t.wMinute,t.wSecond);
        kept=data+name;
        while (places::exists(kept)) kept+=L"+";
        if (!CreateDirectoryW(kept.c_str(),nullptr)) return false;
        kept+=L'\\';
        from=source;
        // UTF-16, so any folder name survives.
        const wstring text=L"\xfeff[Replace]\r\nFrom="+from+L"\r\nKept="+kept+L"\r\n";
        HANDLE file=CreateFileW(note.c_str(),GENERIC_WRITE,0,nullptr,CREATE_ALWAYS,FILE_ATTRIBUTE_NORMAL,nullptr);
        DWORD count=0;
        const DWORD bytes=DWORD(text.size()*sizeof(wchar_t));
        const bool ok=file!=INVALID_HANDLE_VALUE && WriteFile(file,text.data(),bytes,&count,nullptr) && count==bytes && FlushFileBuffers(file);
        if (file!=INVALID_HANDLE_VALUE) CloseHandle(file);
        if (!ok) { DeleteFileW(note.c_str()); RemoveDirectoryW(kept.c_str()); }
        return ok;
    }
    Outcome finish() {
        for (const auto& file:files()) {
            if (!places::exists(data+file) || places::exists(kept+file)) continue;
            if (MoveFileExW((data+file).c_str(),(kept+file).c_str(),MOVEFILE_WRITE_THROUGH)) continue;
            undo();
            return {{},true,true};
        }
        const auto outcome=Import(data).run({inspect(from),inspect(kept)});
        if (outcome.blocked) undo();
        else DeleteFileW(note.c_str());
        return outcome;
    }
};
inline Outcome replace(const wstring& data,const wstring& from) {
    Swap swap(data);
    if (!swap.begin(from)) return {{},true,true};
    return swap.finish();
}
// Runs before anything reads the folder. Later starts find the settings.
inline Outcome firstStart(const wstring& data,const wstring& running,bool defaults=false) {
    if (Swap swap(data);swap.pending()) return swap.finish();
    if (places::exists(data+settingsFile)) return {};
    return Import(data).run(ranked(known(data,running)),defaults);
}
}
