// Keep real Windows raw input registration. Substitute the packet reader
// and decoded HID usages so the routing test needs no physical controller.
#define NOMINMAX
#include <windows.h>
#include <cassert>
#include <cstring>
#include <vector>
#include <cstdio>
extern "C" {
#include <hidusage.h>
#include <hidpi.h>
}
static int descriptors=0;
static UINT __stdcall readDevice(HANDLE device,UINT query,LPVOID data,PUINT size) {
    assert(query==RIDI_PREPARSEDDATA && device);
    if(!data){ *size=64; return 0; }
    assert(*size==64); memset(data,0,*size); ++descriptors;return *size;
}
static UINT __stdcall readPacket(HRAWINPUT src,UINT type,LPVOID data,PUINT size,UINT header){
    assert(type==RID_INPUT && header==sizeof(RAWINPUTHEADER));
    auto raw=reinterpret_cast<RAWINPUT*>(src);
    if(!data){*size=raw->header.dwSize; return 0;}
    assert(*size==raw->header.dwSize);
    std::memcpy(data,raw,*size);return *size;
}
static NTSTATUS __stdcall readUsages(HIDP_REPORT_TYPE type,USAGE page,USHORT link,PUSAGE usages,PULONG count, PHIDP_PREPARSED_DATA desc, PCHAR data,ULONG len){
    assert(type==HidP_Input && page==HID_USAGE_PAGE_BUTTON && link==0 && desc && len==4 && *count>=4);
    *count=0;
    for(int i=0;i<4;++i) if(data[i]) usages[(*count)++]=static_cast<unsigned char>(data[i]);
    return HIDP_STATUS_SUCCESS;
}
#define GetRawInputDeviceInfoW readDevice
#define GetRawInputData readPacket
#define HidP_GetUsages readUsages
#include "controller_buttons.hpp"
#undef GetRawInputDeviceInfoW
#undef GetRawInputData
#undef HidP_GetUsages
int registrations(HWND owner) {
    UINT count=0;
    GetRegisteredRawInputDevices(nullptr,&count,sizeof(RAWINPUTDEVICE));
    if(!count)return 0;
    std::vector<RAWINPUTDEVICE> a(count);
    assert(GetRegisteredRawInputDevices(a.data(),&count,sizeof(RAWINPUTDEVICE))==count);
    int total=0;
    for(auto& d:a)if(d.hwndTarget==owner && d.usUsagePage==HID_USAGE_PAGE_GENERIC &&
       (d.usUsage==HID_USAGE_GENERIC_GAMEPAD || d.usUsage==HID_USAGE_GENERIC_JOYSTICK)){
        assert((d.dwFlags&RIDEV_INPUTSINK)!=0 && (d.dwFlags&RIDEV_DEVNOTIFY)!=0);
        ++total;
    }
    return total;
}
int main(){
    using namespace buttons;
    HWND owner=CreateWindowExW(WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE,L"STATIC",L"Test",WS_POPUP,0,0,1,1,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
    assert(owner);
    Controllers c;
    assert(!registrations(owner));
    c.enable(owner,true);
    assert(registrations(owner)==2);
    alignas(RAWINPUT) unsigned char storage[160]{};
    auto raw=reinterpret_cast<RAWINPUT*>(storage);
    raw->header={RIM_TYPEHID,UINT(offsetof(RAWINPUT,data.hid.bRawData)+16),HANDLE(1),0};
    auto& hid=raw->data.hid;
    hid.dwSizeHid=4;
    hid.dwCount=4;
    unsigned char reports[16]={1,4,0,0,1,4,0,0,0,4,0,0,1,4,128,0};
    memcpy(hid.bRawData,reports,sizeof(reports));
    std::vector<unsigned> presses;
    auto submit=[&](){c.input(reinterpret_cast<HRAWINPUT>(raw),[&](Code key){presses.push_back(key-padBase);});};
    submit();assert((presses==std::vector<unsigned>{1,4,1,128}));
    presses.clear();
    hid.dwCount=1;submit();assert(presses.empty() && descriptors==1);
    raw->header.hDevice=HANDLE(2);submit();
    assert(presses.size()==2 && descriptors==2);
    c.forget(HANDLE(1));
    raw->header.hDevice=HANDLE(1);submit();
    assert(presses.size()==4 && descriptors==3);
    hid.dwCount=1000000;hid.bRawData[0]=7;submit();assert(presses.size()==4);
    c.enable(owner,false);
    assert(!registrations(owner));
    hid.dwCount=1;submit();assert(presses.size()==4);
    DestroyWindow(owner);
    puts("HID registration, simulated packed gamepad reports, held keys, removal and release passed.");
}
