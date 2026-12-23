#pragma once
#include <windows.h>
extern "C" {
#include <hidusage.h>
#include <hidpi.h>
}
#include <map>
#include "buttons.hpp"

namespace buttons {
// Some Bluetooth clickers present as a gamepad or joystick. Subscribe to
// those two top-level HID collections only while picking or using a button.
// Ignore axes. Registration never prevents other apps receiving the report.
class Controllers {
    struct Device {
        std::vector<uint64_t> descriptor;
        PadState buttons;
        bool open(HANDLE device) {
            UINT n=0;
            if (GetRawInputDeviceInfoW(device,RIDI_PREPARSEDDATA,nullptr,&n)!=0 ||
                !n || n>1024*1024) return false;
            descriptor.resize((n+7)/8);
            if (GetRawInputDeviceInfoW(device,RIDI_PREPARSEDDATA,descriptor.data(),&n)==UINT(-1)) {
                descriptor.clear(); return false;
            }
            return true;
        }
    };
    bool active=false;
    std::map<HANDLE,Device> devices;
    std::vector<uint64_t> packet;
public:
    void enable(HWND window,bool on) {
        if (active==on) return;
        DWORD flags=on?(RIDEV_INPUTSINK|RIDEV_DEVNOTIFY):RIDEV_REMOVE;
        HWND target=on?window:nullptr;
        RAWINPUTDEVICE types[]={
            {HID_USAGE_PAGE_GENERIC,HID_USAGE_GENERIC_JOYSTICK,flags,target},
            {HID_USAGE_PAGE_GENERIC,HID_USAGE_GENERIC_GAMEPAD,flags,target}
        };
        if (RegisterRawInputDevices(types,2,sizeof(types[0]))) active=on;
        if (!on) { devices.clear(); packet.clear(); }
    }
    void forget(HANDLE device) { devices.erase(device); }
    template<class Callback> void input(HRAWINPUT event,Callback onPress) {
        if (!active) return;
        UINT n=0;
        if (GetRawInputData(event,RID_INPUT,nullptr,&n,sizeof(RAWINPUTHEADER))!=0 ||
            n<offsetof(RAWINPUT,data.hid.bRawData) || n>1024*1024) return;
        const UINT size=n;
        packet.resize((size+7)/8);
        if (GetRawInputData(event,RID_INPUT,packet.data(),&n,sizeof(RAWINPUTHEADER))!=size) return;
        auto* raw=reinterpret_cast<RAWINPUT*>(packet.data());
        if (!raw->header.hDevice || raw->header.dwType!=RIM_TYPEHID) return;
        auto& hid=raw->data.hid;
        if (!hid.dwSizeHid || hid.dwCount>(size-unsigned(offsetof(RAWINPUT,data.hid.bRawData)))/hid.dwSizeHid) return;
        auto& device=devices[raw->header.hDevice];
        if (device.descriptor.empty() && !device.open(raw->header.hDevice)) return;
        auto desc=reinterpret_cast<PHIDP_PREPARSED_DATA>(device.descriptor.data());
        for (DWORD i=0;i<hid.dwCount;++i) {
            USAGE usages[padCount]{};
            ULONG count=padCount;
            auto report=reinterpret_cast<PCHAR>(hid.bRawData+i*hid.dwSizeHid);
            if (HidP_GetUsages(HidP_Input,HID_USAGE_PAGE_BUTTON,0,usages,&count,desc,
                               report,hid.dwSizeHid)==HIDP_STATUS_SUCCESS && count<=padCount)
                device.buttons.report(usages,count,onPress);
        }
    }
};
} // namespace buttons
