// The WPF window is a short-lived child. Only the recorder owns input,
// model workers and settings. No web engine, port or temporary transcript.
#define NOMINMAX
#include "desktop.hpp"
#include "channel.hpp"
#include <condition_variable>
#include <deque>
#include <memory>
#include <mutex>
#include <thread>
#include <vector>

namespace desktop {
HWND window=nullptr;
unsigned appearance=0;
namespace {
struct Handle {
    HANDLE value=nullptr;
    ~Handle(){reset();}
    void reset(){if(value && value!=INVALID_HANDLE_VALUE)CloseHandle(value);value=nullptr;}
};
struct Link {
    unsigned id=0;
    DWORD pid=0;
    HWND owner=nullptr;
    Handle input,output,process;
    std::mutex mutex;
    std::condition_variable wake;
    std::deque<wstring> incoming,outgoing;
    bool done=false,attached=false,closing=false,card=false;
    wstring route;

    bool read(wstring& text) {
        DWORD bytes=0;
        if (!channel::transfer(input.value,&bytes,sizeof(bytes),false) ||
            !bytes || bytes>2*1024*1024 || bytes%sizeof(wchar_t)) return false;
        text.resize(bytes/sizeof(wchar_t));
        return channel::transfer(input.value,text.data(),bytes,false);
    }
    void listen(){
        wstring text;
        while(read(text)){
            {
                std::lock_guard<std::mutex> guard(mutex);
                if(incoming.size()>=512)break;
                incoming.push_back(std::move(text));
            }
            if (!PostMessageW(owner,action,id,0))break;
        }
        {
            std::lock_guard<std::mutex> guard(mutex);
            done=true;
            incoming.emplace_back();
        }
        wake.notify_one();
        PostMessageW(owner,action,id,0);
    }
    void write(){
        for(;;){
            wstring text;
            {
                std::unique_lock<std::mutex> guard(mutex);
                wake.wait(guard,[&]{return done || !outgoing.empty();});
                if(done)break;
                text=std::move(outgoing.front());
                outgoing.pop_front();
            }
            DWORD bytes=DWORD(text.size()*sizeof(wchar_t));
            if (!channel::transfer(output.value,&bytes,sizeof(bytes),true) ||
                !channel::transfer(output.value,text.data(),bytes,true)) break;
        }
        output.reset();
    }
};
std::shared_ptr<Link> link,card;
unsigned nextId=0;
wstring path(){
    wchar_t file[32768];
    DWORD n=GetModuleFileNameW(nullptr,file,32768);
    if(!n || n>=32768)return {};
    const wstring path(file,n);
    return path.substr(0,path.rfind(L'\\')+1)+L"Desktop\\Studio.exe";
}
bool meetingInBackground(const wstring& route){return route.rfind(L"auto-meet-",0)==0;}
bool launch(Link& l){
    auto file=path();
    if(file.empty())return false;
    wstring cmd=L"\""+file+(l.card?L"\" --answer":L"\" --desktop");
    if(appearance)cmd+=L" "+std::to_wstring(appearance);
    if(meetingInBackground(l.route))cmd+=L" --minimized";
    Handle reader,writer,errors;
    SECURITY_ATTRIBUTES sa{sizeof(sa),nullptr,TRUE};
    if(!CreatePipe(&l.input.value,&writer.value,&sa,0) ||
       !CreatePipe(&reader.value,&l.output.value,&sa,0) ||
       !SetHandleInformation(l.input.value,HANDLE_FLAG_INHERIT,0) ||
       !SetHandleInformation(l.output.value,HANDLE_FLAG_INHERIT,0))return false;
    errors.value=CreateFileW(L"NUL",GENERIC_WRITE,FILE_SHARE_READ|FILE_SHARE_WRITE,&sa,
                             OPEN_EXISTING,0,nullptr);
    if(errors.value==INVALID_HANDLE_VALUE)return false;
    STARTUPINFOEXW si{};
    si.StartupInfo.cb=sizeof(si);
    si.StartupInfo.dwFlags=STARTF_USESTDHANDLES;
    si.StartupInfo.hStdInput=reader.value;
    si.StartupInfo.hStdOutput=writer.value;
    si.StartupInfo.hStdError=errors.value;
    SIZE_T size=0;
    InitializeProcThreadAttributeList(nullptr,1,0,&size);
    std::vector<BYTE> bytes(size);
    si.lpAttributeList=reinterpret_cast<LPPROC_THREAD_ATTRIBUTE_LIST>(bytes.data());
    if(!InitializeProcThreadAttributeList(si.lpAttributeList,1,0,&size))return false;
    HANDLE handles[]={reader.value,writer.value,errors.value};
    PROCESS_INFORMATION pi{};
    bool ok=UpdateProcThreadAttribute(si.lpAttributeList,0,PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
                 handles,sizeof(handles),nullptr,nullptr) &&
        CreateProcessW(file.c_str(),cmd.data(),nullptr,nullptr,TRUE,
            EXTENDED_STARTUPINFO_PRESENT|CREATE_NO_WINDOW,nullptr,nullptr,&si.StartupInfo,&pi);
    DeleteProcThreadAttributeList(si.lpAttributeList);
    if(!ok)return false;
    CloseHandle(pi.hThread);
    l.process.value=pi.hProcess;
    l.pid=pi.dwProcessId;
    if(!l.card)AllowSetForegroundWindow(l.pid);
    return true;
}
bool connect(const std::shared_ptr<Link>& next){
    try{
        std::thread([next]{next->write();}).detach();
        std::thread([next]{next->listen();}).detach();
        return true;
    }catch(...){
        {
            std::lock_guard<std::mutex> guard(next->mutex);
            next->done=true;
        }
        next->wake.notify_one();
        TerminateProcess(next->process.value,1);
        return false;
    }
}
void bringForward(){
    if(!window)return;
    if(IsIconic(window))ShowWindowAsync(window,SW_RESTORE);
    SetForegroundWindow(window);
}
}
bool installed(){
    const auto flags=GetFileAttributesW(path().c_str());
    return flags!=INVALID_FILE_ATTRIBUTES && !(flags&FILE_ATTRIBUTE_DIRECTORY);
}
bool ready(){return link && link->attached && !link->closing && window;}
// The window checks updates itself. When only the tray is running, start
// the managed checker if due. No network or waiting in the hook thread.
bool trayUpdate(uint64_t now,const wchar_t* settings){
    static Handle checker;
    static uint64_t next=now+15000;
    if(checker.value){
        DWORD status=0;
        if(WaitForSingleObject(checker.value,0)!=WAIT_OBJECT_0)return false;
        GetExitCodeProcess(checker.value,&status);
        checker.reset();
        if(status==25){send(L"{\"updateReady\":1}");return true;}
    }
    if(now<next)return false;
    next=now+2*60*60*1000;
    if(link || !GetPrivateProfileIntW(L"Desktop",L"AutoUpdates",1,settings))return false;
    wchar_t value[40]{};
    GetPrivateProfileStringW(L"Desktop",L"LastUpdateCheck",L"",value,40,settings);
    const auto last=std::wcstoull(value,nullptr,10);
    FILETIME time{};
    GetSystemTimeAsFileTime(&time);
    const uint64_t ticks=(uint64_t(time.dwHighDateTime)<<32)+time.dwLowDateTime+504911232000000000ull;
    if(last<=ticks && ticks-last<864000000000ull)return false;
    auto file=path();
    auto cmd=L"\""+file+L"\" --check-updates "+std::to_wstring(GetCurrentProcessId());
    STARTUPINFOW info{};
    info.cb=sizeof(info);
    PROCESS_INFORMATION process{};
    if(CreateProcessW(file.c_str(),cmd.data(),nullptr,nullptr,FALSE,CREATE_NO_WINDOW,nullptr,nullptr,&info,&process)){
        CloseHandle(process.hThread);checker.value=process.hProcess;
    }
    return false;
}
void send(const wstring& json){
    if(!ready())return;
    {
        std::lock_guard<std::mutex> guard(link->mutex);
        if(link->done)return;
        // A blocked window cannot block the hook or accumulate audio meters.
        auto& q=link->outgoing;
        if(!q.empty() && ((json.rfind(L"{\"live\":",0)==0 && q.back().rfind(L"{\"live\":",0)==0) ||
           (json.rfind(L"{\"labDownload\":",0)==0 && q.back().rfind(L"{\"labDownload\":",0)==0) ||
           (json.rfind(L"{\"state\":",0)==0 && q.back().rfind(L"{\"state\":",0)==0)))q.back()=json;
        else if(q.size()<96)q.push_back(json);
    }
    link->wake.notify_one();
}
void close(){
    if(!link)return;
    link->closing=true;
    if(window)PostMessageW(window,WM_CLOSE,0,0);
}
bool take(WPARAM token,wstring& text){
    if(!link || token!=link->id)return false;
    {
        std::lock_guard<std::mutex> guard(link->mutex);
        if(link->incoming.empty())return false;
        text=std::move(link->incoming.front());
        link->incoming.pop_front();
    }
    if(text.empty()){
        auto old=std::move(link);
        window=nullptr;
        PostMessageW(old->owner,closed,0,0);
        if(!old->attached && !old->closing)PostMessageW(old->owner,unavailable,0,0);
        return false;
    }
    if(!link->attached){
        if(text.rfind(L"@window\x1f",0)!=0)return false;
        auto h=reinterpret_cast<HWND>(std::wcstoull(text.c_str()+8,nullptr,10));
        DWORD pid=0;
        if(!h || !GetWindowThreadProcessId(h,&pid) || pid!=link->pid)return false;
        window=h;
        link->attached=true;
        if(link->closing){close();return false;}
        if(!meetingInBackground(link->route))bringForward();
        send(L"{\"page\":\""+link->route+L"\"}");
        text=L"init";
        return true;
    }
    if(text.rfind(L"@media\x1f",0)==0){
        auto cmd=std::wcstoul(text.c_str()+7,nullptr,10);
        if(cmd && cmd<128)PostMessageW(link->owner,WM_APPCOMMAND,
            reinterpret_cast<WPARAM>(window),MAKELPARAM(0,cmd));
        return false;
    }
    return ready();
}
void open(HWND host,const wstring& route){
    if(link){
        link->route=route;
        if(ready()){
            if(!meetingInBackground(route))bringForward();
            send(L"{\"page\":\""+route+L"\"}");
        }
        return;
    }
    auto next=std::make_shared<Link>();
    next->id=++nextId;
    next->owner=host;
    next->route=route;
    if(!launch(*next)){PostMessageW(host,unavailable,0,0);return;}
    link=next;
    if(!connect(next)){
        link.reset();
        PostMessageW(host,unavailable,0,0);
    }
}
bool openCard(HWND host){
    closeCard();
    auto next=std::make_shared<Link>();
    next->id=++nextId;
    next->owner=host;
    next->card=true;
    if(!launch(*next) || !connect(next))return false;
    card=next;
    return true;
}
void sendCard(const wstring& json){
    if(!card)return;
    {
        std::lock_guard<std::mutex> guard(card->mutex);
        card->outgoing.push_back(json);
    }
    card->wake.notify_one();
}
// The window closes itself at the end of its input.
void closeCard(){
    if(!card)return;
    {
        std::lock_guard<std::mutex> guard(card->mutex);
        card->done=true;
    }
    card->wake.notify_one();
    card.reset();
}
bool takeCard(WPARAM token,wstring& text){
    if(!card || token!=card->id)return false;
    {
        std::lock_guard<std::mutex> guard(card->mutex);
        if(card->incoming.empty())return false;
        text=std::move(card->incoming.front());
        card->incoming.pop_front();
    }
    if(text.empty()){card.reset();text=L"closed";}
    return true;
}
} // namespace desktop
