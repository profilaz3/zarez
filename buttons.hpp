#pragma once
#include <algorithm>
#include <array>
#include <bitset>
#include <cstdint>
#include <string>
#include <vector>

// Only a user-confirmed logical button is stored. No device IDs or input
// sequences are recorded. The low byte uses Windows virtual-key values.
namespace buttons {
using Code=unsigned;
constexpr Code alt=1<<8, ctrl=2<<8, shift=4<<8, win=8<<8;
constexpr Code middle=4, side1=5, side2=6;
constexpr Code mute=0xad, next=0xb0, previous=0xb1, stop=0xb2, play=0xb3;
constexpr Code padBase=0x2000, padCount=128;
constexpr Code finishFlag=1<<16, selectionFlag=1<<17;
constexpr Code key(Code code) { return code&255; }
constexpr bool pad(Code code) { return code>padBase && code<=padBase+padCount; }
constexpr bool mouse(Code code) { return !pad(code) && key(code)>=middle && key(code)<=side2; }
constexpr bool transport(Code code) { return code>=next && code<=play; }
constexpr bool media(Code code) { return key(code)>=mute && key(code)<=play; }
constexpr bool valid(Code code) {
    if (pad(code)) return true;
    const auto k=key(code);
    // Leave the two primary mouse buttons, modifiers, escape (cancel),
    // IME input, Unicode packets and system-reserved chords alone.
    if (code>0xfff || k<4 || k==7 || k==0xff || k==0x1b ||
        (k>=0x10 && k<=0x12) || (k>=0xa0 && k<=0xa5) ||
        k==0x5b || k==0x5c || k==0xe5 || k==0xe7) return false;
    if (code==(win|'L') || code==(ctrl|alt|0x2e) || code==(alt|9) ||
        code==(alt|shift|9) || code==(win|9) || code==(alt|0x73)) return false;
    return true;
}

// HID gamepads send a complete button state on every report, including
// when only a joystick axis moved. Act only once on each rising edge.
struct PadState {
    std::bitset<padCount> held;
    template<class Callback>
    void report(const unsigned short* usages,unsigned count,Callback onPress) {
        std::bitset<padCount> down;
        for (unsigned i=0;i<count;++i) {
            const auto id=usages[i];
            if (id && id<=padCount) down.set(id-1);
        }
        auto pressed=down&~held;
        held=down;
        if (pressed.any()) for (unsigned i=0;i<padCount;++i)
            if (pressed[i]) onPress(padBase+i+1);
    }
};

struct Binding {
    Code code;
    bool finishOnly;
    bool selection=false; // edit or ask about selected text
};
struct Assignments {
    std::vector<Binding> list;
    const Binding* find(Code code) const {
        for (const auto& b:list) if (b.code==code) return &b;
        return nullptr;
    }
    bool set(Code code,bool finishOnly,bool selection=false) {
        if (!valid(code)) return false;
        for (auto& b:list) if (b.code==code) { b={code,finishOnly,selection}; return true; }
        if (list.size()>=64) return false;
        list.push_back({code,finishOnly,selection});
        return true;
    }
    void erase(Code code) {
        list.erase(std::remove_if(list.begin(),list.end(),[=](const auto& b){return b.code==code;}),list.end());
    }
    std::wstring serialize() const {
        std::wstring out;
        for (auto& b:list) {
            if (!out.empty()) out+=L',';
            out+=std::to_wstring(b.code|(b.finishOnly?finishFlag:b.selection?selectionFlag:0));
        }
        return out;
    }
    void load(const std::wstring& text) {
        list.clear();
        size_t pos=0;
        while (pos<text.size()) {
            auto end=text.find(L',',pos);
            auto item=text.substr(pos,end-pos);
            if (!item.empty() && item.size()<=6 && item.find_first_not_of(L"0123456789")==std::wstring::npos) {
                auto value=Code(std::stoul(item));
                set(value&~(finishFlag|selectionFlag),(value&finishFlag)!=0,(value&finishFlag)==0 && (value&selectionFlag)!=0);
            }
            if (end==std::wstring::npos) break;
            pos=end+1;
        }
    }
};

enum class Signal { Toggle, Play, Pause };
enum class Result { Pass, Consume, Show, Begin, Finish, Busy };
struct State {
    bool recording=false, busy=false, blocked=false;
};

struct Router {
    Assignments assigned;
    bool leftAlt=true;
    bool choosing=false;
    Code candidate=0;
    unsigned checks=0;
    Code last=0;
    uint64_t lastAt=0;
    // Pairs a swallowed key down with its release, even after focus,
    // modifiers or the binding changes. Other keys are never tracked.
    std::array<bool,256> consumed{};

    void listen(Code selected=0) {
        choosing=true;
        candidate=selected;
        checks=0;
        last=0;
    }
    void leave() { choosing=false; candidate=0; checks=0; }
    bool wantsMouse() const {
        if (choosing) return !candidate || mouse(candidate);
        for (const auto& b:assigned.list) if (mouse(b.code)) return true;
        return false;
    }
    bool wantsPad() const {
        if (choosing) return !candidate || pad(candidate);
        for (const auto& b:assigned.list) if (pad(b.code)) return true;
        return false;
    }
    bool accepts(Code code,bool recording) const {
        if (choosing) return !candidate || code==candidate;
        const auto* b=assigned.find(code);
        return b && (!b->finishOnly || recording);
    }
    bool debounce(Code code,uint64_t now) {
        // A single headset tap can come through both the keyboard and
        // Windows media session. Do not toggle twice for those duplicates.
        if (last==code && now-lastAt<(media(code)?450u:125u)) return true;
        last=code; lastAt=now;
        return false;
    }
    Result press(Code code,Signal signal,State state,uint64_t now) {
        if (state.blocked || !valid(code) || !accepts(code,state.recording)) return Result::Pass;
        if (debounce(code,now)) return Result::Consume;
        if (choosing) {
            candidate=code;
            ++checks;
            return Result::Show;
        }
        if (state.recording)
            return signal==Signal::Play?Result::Consume:Result::Finish;
        if (signal==Signal::Pause) return Result::Consume;
        return state.busy?Result::Busy:Result::Begin;
    }
    Result physical(Code code,bool up,State state,uint64_t now) {
        auto& down=consumed[key(code)];
        if (down) {
            if (up) down=false;
            return Result::Consume;
        }
        if (up) return Result::Pass;
        auto result=press(code,Signal::Toggle,state,now);
        if (result!=Result::Pass) down=true;
        return result;
    }
};
} // namespace buttons
