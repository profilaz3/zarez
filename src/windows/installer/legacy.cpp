// Keep existing shortcuts and "Start on CPU.cmd" working after a portable upgrade.
#include <windows.h>
#include <shellapi.h>
#include <string>
#include "brand.hpp"

int WINAPI wWinMain(HINSTANCE,HINSTANCE,LPWSTR,int) {
    wchar_t path[MAX_PATH];
    const auto size=GetModuleFileNameW(nullptr,path,MAX_PATH);
    if (!size || size>=MAX_PATH) return 1;
    const std::wstring folder=std::wstring(path,size).substr(0,std::wstring(path,size).find_last_of(L'\\'));
    const auto target=folder+L"\\" APP_TITLE L".exe";
    std::wstring command=L"\""+target+L"\"";
    int count=0;
    auto args=CommandLineToArgvW(GetCommandLineW(),&count);
    if (!args) return 1;
    for (int i=1;i<count;i++) {
        if (!lstrcmpW(args[i],L"--cpu")||!lstrcmpW(args[i],L"--startup")) {
            command+=L" ";
            command+=args[i];
        }
    }
    LocalFree(args);
    STARTUPINFOW si{};
    si.cb=sizeof(si);
    PROCESS_INFORMATION child{};
    if (!CreateProcessW(target.c_str(),command.data(),nullptr,nullptr,FALSE,0,nullptr,
                        folder.c_str(),&si,&child)) {
        MessageBoxW(nullptr,L"Open " APP_TITLE L".exe in your installation folder.",APP_TITLE,MB_ICONERROR);
        return 1;
    }
    CloseHandle(child.hThread);
    CloseHandle(child.hProcess);
    return 0;
}
