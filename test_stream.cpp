#include "stream_session.hpp"
#include "stream_text.hpp"
#include <cassert>
#include <clocale>
#include <future>
#include <thread>

namespace {
constexpr size_t frame=rate*160/1000;
struct Fake {
    unsigned begins=0,ends=0,resets=0,calls=0;
    Audio seen;
    std::promise<void> feeding;
    void beginStream() { ++begins; }
    void resetStream() { ++resets; }
    speech::Delta stream(const Audio& pcm,bool end) {
        assert(pcm.size()<=frame && (end || pcm.size()==frame));
        seen.insert(seen.end(),pcm.begin(),pcm.end());
        ++calls;
        if (calls==2) feeding.set_value();
        if (end) { ++ends; return {" done.",""}; }
        if (calls==1) return {"Go"," to town"};
        if (calls==2) return {" home",""};
        return {};
    }
};
void transport() {
    using namespace std::chrono_literals;
    live::Session s;
    Fake decoder;
    std::thread worker([&]{s.run(decoder);});
    auto fed=decoder.feeding.get_future();
    Audio a(903,71),b(frame*2-903,123);
    s.push(a);s.push(b);
    assert(a.empty() && b.empty());
    assert(fed.wait_for(2s)==std::future_status::ready);
    // A feed completes with the mic still open, with no pause, end or flush.
    auto first=s.take();
    assert(!first.empty() && !first[0].boundary && first[0].text.stable=="Go" && first[0].text.preview==" to town");
    Audio quiet(frame*13,0),tail(523,411);
    s.push(quiet);s.push(tail,true);
    worker.join();
    auto more=s.take();
    first.insert(first.end(),more.begin(),more.end());
    assert(first.size()==4 && first[1].text.stable==" home");
    assert(first[2].boundary && first[2].text.stable.empty() && first[3].text.stable==" done." && first[3].boundary);
    assert(decoder.begins==1 && decoder.ends==1 && decoder.resets==0);
    assert(s.samples==15*frame+523 && s.updates==3 && decoder.seen.size()==s.samples);
    for (size_t i=0;i<decoder.seen.size();++i)
        assert(decoder.seen[i]==(i<903?71:i<frame*2?123:i<frame*15?0:411));
    s.clear();
    Fake interrupted;
    auto feeding=interrupted.feeding.get_future();
    std::thread cancel([&]{s.run(interrupted);});
    a.resize(frame*2,22);s.push(a);
    assert(feeding.wait_for(2s)==std::future_status::ready);
    s.cancel();cancel.join();
    assert(s.take().empty() && interrupted.ends==0 && interrupted.resets==1);
    s.clear();
    Fake next;
    a.resize(rate*4,0);s.push(a);
    assert(s.backlogSeconds()==4);
    s.cancel();assert(s.backlogSeconds()==0);s.clear();
    s.push(a,true);s.run(next);
    assert(next.ends==1 && next.resets==0 && next.seen.empty() && s.samples==0);
    auto end=s.take();
    assert(end.size()==1 && end.front().text.stable==" done.");
    s.clear();
    Fake beforeStart;
    s.cancel();s.run(beforeStart);
    assert(beforeStart.resets==1 && beforeStart.calls==0 && s.take().empty());
    s.clear();
    Fake speaking;
    Audio ongoing(15*frame,3000);
    s.push(ongoing,true);
    s.run(speaking);
    auto packets=s.take();
    assert(packets.size()==3 && packets.back().boundary && !packets[1].boundary);
}

struct Text {
    std::wstring out;
    live::Transcript stream;
    bool commands=true,stopped=false;
    const dictionary::Matcher* rules=nullptr;
    void add(std::wstring value,bool boundary=false,std::wstring preview=L"") {
        auto pieces=stream.add(value,preview,boundary,commands,rules);
        for (auto& part:pieces) {
            if (part.whole) stopped=voice::dictate(out,part.text,L"",commands,rules);
            else live::append(out,part,commands,rules);
            if (stopped) break;
        }
    }
    void chars(std::wstring input) {
        for (wchar_t c:input) add(std::wstring(1,c));
        add(L"",true);
    }
};
void text() {
    Text t;
    t.add(L"The",false,L" old");
    assert(t.out.empty() && t.stream.tail()==L"The old");
    t.add(L" new project in Sept",false,L"um");
    assert(t.out==L"The new project in" && t.stream.tail()==L" Septum");
    t.add(L"ember",false,L".");
    assert(t.stream.tail()==L" September.");
    t.add(L" is ready. Can you check",false);
    assert(t.out==L"The new project in September is ready. Can you");
    t.add(L"?",true);
    assert(t.out==L"The new project in September is ready. Can you check?" && t.stream.tail().empty());
    t.stream.clear();
    assert(t.stream.tail().empty());
    Text next;
    next.add(L"New project");
    assert(next.out==L"New" && next.stream.tail()==L" project");
    next.add(L" stop listening to the radio.",true);
    assert(!next.stopped && next.out==L"New project stop listening to the radio.");
    Text quiet;
    quiet.commands=false;quiet.add(L"Sep",true);quiet.add(L"tember",true);quiet.add(L".",true);
    assert(quiet.out==L"September.");
    Text ordinary;
    ordinary.chars(L"The period of time is short. Repeat previous work.");
    assert(ordinary.out==L"The period of time is short. Repeat previous work.");
    Text command;
    command.add(L"Ready. Stop lis");
    assert(!command.stopped && command.out==L"Ready.");
    command.add(L"tening.",true);
    assert(command.stopped && command.out==L"Ready.");
    for (auto phrase:{L"delete the last word",L"upper case that word",L"make the last word lowercase",
                       L"replace the project with a new project",L"undo last edit",L"next paragraph"}) {
        live::Transcript input;
        for (auto c:std::wstring(phrase)) assert(input.add(std::wstring(1,c),L"",false,true,nullptr).empty());
        auto utterance=input.add(L"",L"",true,true,nullptr);
        assert(utterance.size()==1 && utterance.front().whole && utterance.front().text==phrase);
    }
    Text line;
    line.chars(L"First, new line second new paragraph third");
    assert(line.out==L"First\r\nsecond\r\n\r\nthird");
    Text spaced;
    spaced.add(L"One  two   new    li");
    spaced.add(L"ne three new  paragraph four");
    spaced.add(L"!",true);
    assert(spaced.out==L"One  two\r\nthree\r\n\r\nfour!");
    Text literal;
    literal.commands=false;literal.chars(L"Stop listening. New line.");
    assert(!literal.stopped && literal.out==L"Stop listening. New line.");
    Text accented;
    accented.chars(L"Željko's first café. Voilà!");
    assert(accented.out==L"Željko's first café. Voilà!");
    Text east;
    east.add(L"今日は");assert(east.out==L"今日は" && east.stream.tail().empty());
    east.add(L"晴れ。新项目");assert(east.out==L"今日は晴れ。新项目");
    east.add(L"会在Sept");assert(east.stream.tail()==L"Sept");
    east.add(L"ember上线。",true);assert(east.out==L"今日は晴れ。新项目会在September上线。");
    dictionary::Book book;
    assert(book.set(dictionary::none,{L"new york",L"NY",false}).empty());
    assert(book.set(dictionary::none,{L"new york city",L"NYC",false}).empty());
    assert(book.set(dictionary::none,{L"my signature",L"Regards,\r\nZoe",true}).empty());
    assert(book.set(dictionary::none,{L"say goodnight",L"Stop listening.",false}).empty());
    dictionary::Matcher rules(book);
    Text cities; cities.rules=&rules;
    cities.chars(L"Go to New York City or New York, please.");
    assert(cities.out==L"Go to NYC or NY, please.");
    Text signature;signature.rules=&rules;signature.chars(L"My signature.");
    assert(signature.out==L"Regards,\r\nZoe");
    Text safe;safe.rules=&rules;safe.chars(L"I can say goodnight now.");
    assert(safe.out==L"I can Stop listening. now." && !safe.stopped);
}
}

int main() {
    std::setlocale(LC_CTYPE,"");
    transport();text();
}
