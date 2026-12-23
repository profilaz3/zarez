#include "microphone.hpp"
#include <cassert>

using namespace microphone;

struct Fake {
    static inline Inputs available;
    static inline wstring blocked,failed,opened;
    static inline bool stalled=false;
    static inline std::vector<wstring> attempted;
    Inputs inputs() { return available; }
    wstring defaultId() {
        for (auto& d:available) if (d.standard) return d.id;
        return {};
    }
    bool connect(const Input& input,Audio&) {
        attempted.push_back(input.id);
        if (input.id==blocked) return false;
        opened=input.id;
        return true;
    }
    bool receive(Audio& audio) {
        if (opened==failed) return false;
        if (!stalled) audio.push_back(opened==L"b"?42:0);
        return true;
    }
    void disconnect(Audio&) { opened.clear(); }
};

int main() {
    assert(decode(encode(L"{7}\u017deljko; ~\"  "))==L"{7}\u017deljko; ~\"  ");
    assert(decode(L"junk").empty() && decode(L"002").empty());
    Input a{L"a",L"Same name",true,true}, b{L"b",L"Same name",false,true}, c{L"c",L"Line",false};
    Recorder<Fake> r;
    assert(!r.open(L"",1));
    Fake::available={c,b,a};
    assert(r.open(L"",2) && r.active.id==L"a");
    assert(r.read(5000)==State::Live && r.peak==0); // silent but healthy
    Fake::failed=L"a";
    assert(r.read(5050)==State::Switched && r.active.id==L"b");
    assert(r.read(5100)==State::Live && r.peak==42);
    assert(r.samples==Audio({0,42})); // retain audio across the switch
    Fake::available.clear();
    Fake::failed=L"b";
    assert(r.read(5150)==State::Waiting && r.waiting());
    Fake::failed.clear();
    Fake::available={a};
    assert(r.read(5500)==State::Waiting);
    assert(r.read(5550)==State::Switched && r.active.id==L"a");
    r.close();
    assert(Fake::opened.empty() && r.samples.size()==2);

    // Only Auto may use a fallback, even when names are identical.
    Fake::available={b,a};
    Fake::blocked=L"a";
    assert(!r.open(L"a",6000));
    assert(r.open(L"",6000) && r.active.id==L"b");
    assert(r.samples.empty());
    assert(!r.open(L"absent",6100));
    Fake::blocked.clear();
    assert(r.open(L"b",6200) && r.active.id==L"b");
    Fake::available={a};
    Fake::failed=L"b";
    Fake::attempted.clear();
    assert(r.read(6250)==State::Waiting);
    assert(r.read(9000)==State::Waiting);
    assert(r.read(10250)==State::Lost && Fake::attempted.empty());
    r.close();

    Fake::failed.clear();
    Fake::available={a,b};
    assert(r.open(L"",12000));
    a.standard=false; b.standard=true;
    Fake::available={a,b};
    Fake::blocked=L"b";
    assert(r.read(13000)==State::Live && r.active.id==L"a" && Fake::opened==L"a");
    Fake::blocked.clear();
    assert(r.read(14000)==State::Switched && r.active.id==L"b");
    Fake::stalled=true;
    assert(r.read(14500)==State::Live && r.active.id==L"b");
    assert(r.read(16500)==State::Switched && r.active.id==L"a");
    Fake::available.clear();
    assert(r.read(19000)==State::Waiting);
    assert(r.read(20900)==State::Lost);
    r.close();

    // A locked headset can reappear within the recovery window.
    Fake::stalled=false;
    Fake::available={a,b};
    assert(r.open(L"a",25000));
    assert(r.read(27000)==State::Live && r.active.id==L"a");
    Fake::available={b};
    Fake::failed=L"a";
    assert(r.read(27050)==State::Waiting);
    Fake::available={b,a};
    Fake::failed.clear();
    assert(r.read(27500)==State::Switched && r.active.id==L"a");
    r.close();
}
