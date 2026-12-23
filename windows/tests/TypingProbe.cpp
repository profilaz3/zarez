#define NOMINMAX
#include <windows.h>
#include <cstdio>
#include <string>
int main() {
    if (!FindWindowW(L"CohereDictationStatus",nullptr)) return 2;
    HWND w=CreateWindowExW(0,L"EDIT",L"",(WS_OVERLAPPEDWINDOW|WS_VISIBLE|ES_MULTILINE|ES_AUTOVSCROLL),
                           51,40,853,150,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
    if (!w) return 3;
    SendMessageW(w,WM_SETFONT,WPARAM(GetStockObject(DEFAULT_GUI_FONT)),1);
    SendMessageW(w,EM_LIMITTEXT,32767,0);
    SetForegroundWindow(w);
    SetFocus(w);
    if (GetForegroundWindow()!=w) return 4;
    const ULONGLONG start=GetTickCount64();
    int n=0,changes=0;
    ULONGLONG first=0,latest=0,at=0;
    MSG msg;
    puts("Blank text field ready");fflush(stdout);
    while(IsWindow(w)) {
        while(PeekMessageW(&msg,nullptr,0,0,PM_REMOVE)){TranslateMessage(&msg);DispatchMessageW(&msg);}
        const ULONGLONG elapsed=GetTickCount64()-start;
        int count=GetWindowTextLengthW(w);
        if (count<n) return 5;
        if (count!=n) {
            if(!changes) first=elapsed;
            latest=elapsed;
            ++changes;
            n=count;
        }
        if (elapsed>=at) {
            printf("elapsed %llu ms, %d changes, %d chars\n",elapsed,changes,n);
            fflush(stdout);at+=15000;
        }
        if (elapsed>359000)break;
        MsgWaitForMultipleObjects(0,nullptr,FALSE,50,QS_ALLINPUT);
    }
    std::wstring value(size_t(n)+1,0);
    if (GetWindowTextW(w,value.data(),n+1)!=n) return 6;
    auto times=[&](const std::wstring& word){
        unsigned result=0;
        for (size_t pos=0;(pos=value.find(word,pos))!=value.npos;pos+=word.size())++result;
        return result;
    };
    printf("First update at %llu ms, last at %llu ms, %d changes, %d characters\n",first,latest,changes,n);
    printf("Occurrences of September %u, schedule %u, design %u, lunch %u\n",times(L"September"),times(L"schedule"),times(L"design"),times(L"lunch"));
    printf("First and last words: [%.44ls] [%.44ls]\n",value.c_str(),n<44?value.c_str():value.c_str()+n-44);
    if (first>=14000 || latest<330000 || changes<200 || n<3400 || times(L"September")<21 || times(L"lunch")<21)return 7;
    puts("PASS. Live text continued across the five-minute idle threshold.");
    return 0;
}
