#include <thread>
// Data from earlier copies: which copy wins, what moves, what is linked, and
// how a replaced set of files is kept. Uses its own temporary folder.
#undef NDEBUG
#include <cassert>
#include <iostream>
#include "earlier.hpp"
#include "history_file.hpp"

using std::wstring;
namespace {
void put(const wstring& path,const std::string& text) {
    HANDLE f=CreateFileW(path.c_str(),GENERIC_WRITE,0,nullptr,CREATE_ALWAYS,0,nullptr);
    DWORD n=0;
    assert(f!=INVALID_HANDLE_VALUE && WriteFile(f,text.data(),DWORD(text.size()),&n,nullptr));
    CloseHandle(f);
}
std::string get(const wstring& path) {
    HANDLE f=CreateFileW(path.c_str(),GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,0,nullptr);
    if (f==INVALID_HANDLE_VALUE) return "missing";
    std::string text(4096,0);
    DWORD n=0;
    ReadFile(f,text.data(),4096,&n,nullptr);
    CloseHandle(f);
    text.resize(n);
    return text;
}
void model(const wstring& folder,const char* key) {
    const auto* m=speech::find(key);
    HANDLE f=CreateFileW((folder+earlier::weights(*m)).c_str(),GENERIC_WRITE,0,nullptr,CREATE_ALWAYS,0,nullptr);
    LARGE_INTEGER end; end.QuadPart=LONGLONG(m->bytes);
    assert(f!=INVALID_HANDLE_VALUE && SetFilePointerEx(f,end,nullptr,FILE_BEGIN) && SetEndOfFile(f));
    CloseHandle(f);
}
bool present(const wstring& folder,const char* key) {
    const auto* m=speech::find(key);
    return writing::fileAt(folder+earlier::weights(*m),m->bytes);
}
std::string stats(int rows) {
    std::string text="Date,Time\n";
    for (int i=0;i<rows;++i) text+="20261223,1,2\n";
    return text;
}
}
int main() {
    wchar_t temp[MAX_PATH];
    GetTempPathW(MAX_PATH,temp);
    const wstring root=wstring(temp)+L"ZarezEarlier "+std::to_wstring(GetTickCount64())+L"\u017e\\";
    const auto old=root+L"Zarez\\",fresh=root+L"Zarez Fresh\\",data=root+L"Data\\",data2=root+L"Second\\";
    for (const auto& folder:{root,old,old+L"Recordings\\",old+L"Recordings\\one\\",old+L"Recordings\\two\\",fresh,data,data2})
        assert(CreateDirectoryW(folder.c_str(),nullptr));
    assert(!earlier::holds(old));

    // The busy copy has settings with history off. The program's own folder
    // was used twice and is newer.
    put(old+L"CohereDictation.ini","[Dictation]\r\nSpeechModel=speech-tiny\r\nTheme=4\r\nKeepHistory=0\r\n");
    put(old+L"DictationStats.csv",stats(40));
    put(old+L"PersonalDictionary.tsv","old words");
    put(old+L"DictationHistory.tsv","old history");
    put(old+L"Recordings\\options.json","{}");
    put(old+L"Recordings\\one\\meeting.json","first");
    put(old+L"Recordings\\one\\audio.wav","sound");
    put(old+L"Recordings\\two\\meeting.json","second");
    model(old,"speech-tiny");
    put(fresh+L"CohereDictation.ini","[Dictation]\r\nTheme=1\r\n");
    put(fresh+L"DictationStats.csv",stats(2));
    put(fresh+L"PersonalDictionary.tsv","new words");
    put(fresh+L"WritingPrompts.tsv","new prompts");
    put(fresh+L"DictationHistory.tsv","new history");
    model(fresh,"speech-base");
    places::program=fresh;

    const auto order=earlier::ranked({fresh,old});
    assert(order.front().folder==old && order.front().dictations==40);
    const auto found=earlier::known(data,old);
    assert(std::count(found.begin(),found.end(),old)==1 && std::count(found.begin(),found.end(),fresh)==1);
    put(data+L"PersonalDictionary.tsv","mine"); // a start that was interrupted
    // Settings can be write-protected, or in use for a moment.
    SetFileAttributesW((old+earlier::settingsFile).c_str(),FILE_ATTRIBUTE_READONLY);
    HANDLE held=CreateFileW((old+earlier::settingsFile).c_str(),GENERIC_READ,0,nullptr,OPEN_EXISTING,0,nullptr);
    assert(held!=INVALID_HANDLE_VALUE);
    std::thread release([&] { Sleep(500);CloseHandle(held); });
    auto outcome=earlier::Import(data).run(order);
    release.join();
    assert(!(GetFileAttributesW((data+earlier::settingsFile).c_str())&FILE_ATTRIBUTE_READONLY));
    SetFileAttributesW((old+earlier::settingsFile).c_str(),FILE_ATTRIBUTE_NORMAL);
    assert(outcome.from==old && !outcome.skipped);
    const auto ini=data+L"CohereDictation.ini";
    assert(GetPrivateProfileIntW(L"Dictation",L"Theme",0,ini.c_str())==4);
    assert(GetPrivateProfileIntW(L"Dictation",L"KeepHistory",7,ini.c_str())==7);
    assert(GetPrivateProfileIntW(L"Dictation",earlier::shared,0,ini.c_str())==1);
    assert(get(data+L"PersonalDictionary.tsv")=="mine" && get(data+L"DictationHistory.tsv")=="old history");
    assert(get(data+L"WritingPrompts.tsv")=="new prompts" && get(data+L"DictationStats.csv")==stats(40));
    assert(get(data+L"Recordings\\one\\audio.wav")=="sound" && get(data+L"Recordings\\two\\meeting.json")=="second");
    assert(present(data,"speech-tiny") && present(data,"speech-base"));
    // Another copy stays complete. Our own folder gives up its large files.
    assert(present(old,"speech-tiny") && get(old+L"Recordings\\one\\meeting.json")=="first");
    // It also gives up what was copied from it, and nothing else.
    assert(!present(fresh,"speech-base") && get(fresh+L"PersonalDictionary.tsv")=="new words");
    assert(!places::exists(fresh+L"WritingPrompts.tsv") && places::exists(fresh+earlier::settingsFile) && places::exists(old+earlier::settingsFile));
    // Later starts leave everything alone.
    assert(earlier::firstStart(data,old).from.empty());

    // A PC without an earlier copy still gets settings, with history kept.
    outcome=earlier::Import(data2).run({});
    assert(outcome.from.empty() && !outcome.skipped && writing::fileAt(data2+L"CohereDictation.ini"));

    // Choosing another folder swaps the personal files and keeps the old set.
    assert(earlier::locate(old+L"Recordings",data)==old && earlier::locate(old.substr(0,old.size()-1),data)==old);
    assert(earlier::locate(root+L"nothing",data).empty());
    WritePrivateProfileStringW(L"Dictation",L"KeepHistory",L"0",ini.c_str());
    outcome=earlier::replace(data,fresh);
    assert(!outcome.skipped && outcome.from==fresh);
    assert(GetPrivateProfileIntW(L"Dictation",L"Theme",0,ini.c_str())==1);
    assert(get(data+L"PersonalDictionary.tsv")=="new words" && get(data+L"DictationHistory.tsv")=="new history");
    assert(present(data,"speech-tiny") && get(data+L"Recordings\\one\\audio.wav")=="sound");
    wstring kept;
    earlier::entries(data,[&](const wstring& name,bool folder) { if (folder && name.rfind(L"Replaced ",0)==0) kept=data+name+L"\\"; });
    assert(!kept.empty() && get(kept+L"PersonalDictionary.tsv")=="mine" && get(kept+L"DictationStats.csv")==stats(40));
    // A choice made in the shared folder survives going back to it.
    outcome=earlier::replace(data,kept);
    assert(!outcome.skipped && GetPrivateProfileIntW(L"Dictation",L"KeepHistory",7,ini.c_str())==0);
    assert(get(data+L"PersonalDictionary.tsv")=="mine");

    // A swap that stopped halfway continues at the next start.
    {
        earlier::Swap swap(data);
        assert(!swap.pending() && swap.begin(old));
        wstring half;
        earlier::entries(data,[&](const wstring& name,bool folder) { if (folder && name.rfind(L"Replaced ",0)==0) half=std::max(half,name); });
        assert(MoveFileW((data+L"PersonalDictionary.tsv").c_str(),(data+half+L"\\PersonalDictionary.tsv").c_str()));
    }
    outcome=earlier::firstStart(data,L"");
    assert(outcome.from==old && !outcome.skipped && get(data+L"PersonalDictionary.tsv")=="old words");
    assert(GetPrivateProfileIntW(L"Dictation",L"Theme",0,ini.c_str())==4 && !places::exists(data+L"Replacing.ini"));

    // Settings that stay locked change nothing until they can be read.
    const auto data3=root+L"Third\\";
    assert(CreateDirectoryW(data3.c_str(),nullptr));
    held=CreateFileW((old+earlier::settingsFile).c_str(),GENERIC_READ,0,nullptr,OPEN_EXISTING,0,nullptr);
    outcome=earlier::Import(data3).run({earlier::inspect(old)});
    assert(outcome.blocked && !places::exists(data3+earlier::settingsFile) && !places::exists(data3+earlier::historyFile));
    outcome=earlier::replace(data,old);
    assert(outcome.blocked && get(data+L"PersonalDictionary.tsv")=="old words" && places::exists(ini) && !places::exists(data+L"Replacing.ini"));
    outcome=earlier::Import(data3).run({earlier::inspect(old)},true);
    assert(outcome.skipped && !outcome.blocked && places::exists(data3+earlier::settingsFile) && get(data3+earlier::historyFile)=="old history");
    CloseHandle(held);

    // History that cannot be read is never written over.
    assert(SetCurrentDirectoryW(data3.c_str()));
    Recent saved,now;
    saved.limit=now.limit=10;
    saved.add(L"before",L"09:00:00");
    assert(history::store(saved.encode()));
    history::keep=true;
    held=CreateFileW(history::path,GENERIC_READ,0,nullptr,OPEN_EXISTING,0,nullptr);
    history::load(now);
    now.add(L"after",L"10:00:00");
    history::save(now);
    assert(history::unread && history::failed);
    CloseHandle(held);
    history::save(now);
    assert(!history::failed && now.entries.size()==2 && now.entries[0].text==L"after" && now.entries[1].text==L"before");
    Recent again;
    again.limit=10;
    history::load(again);
    assert(again.entries.size()==2);
    SetCurrentDirectoryW(temp);

    wstring doomed=root; doomed.back()=L'\0'; doomed+=L'\0';
    SHFILEOPSTRUCTW job{};
    job.wFunc=FO_DELETE; job.pFrom=doomed.c_str(); job.fFlags=FOF_NO_UI;
    SHFileOperationW(&job);
    std::cout<<"Earlier copies, shared data folder and replaced files passed\n";
}
