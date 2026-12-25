#include "model_files.hpp"
#include "speech_text.hpp"
#include "speaker_timeline.hpp"
#include "model_memory.hpp"
#include <cassert>
#include <set>
#include <string_view>

int main() {
    memory::Pressure pressure;
    constexpr uint64_t gib=1ULL<<30;
    assert(!pressure.observe(12*gib,2*gib,1000));
    assert(!pressure.observe(12*gib,0,3000)); // A short spike.
    assert(!pressure.observe(0,0,5000)); // Missing telemetry.
    assert(!pressure.observe(12*gib,gib/2,7000));
    assert(pressure.observe(12*gib,gib/2,9000));
    assert(!pressure.observe(12*gib,gib/2,19000)); // Recording interrupted polling.
    assert(!pressure.observe(24*gib,2*gib,21000));
    assert(!pressure.observe(4*gib,gib/2,23000));
    assert(!pressure.observe(4*gib,0,25000));
    assert(pressure.observe(4*gib,0,27000));
    using namespace speech;
    static_assert(std::size(models)==20);
    static_assert(!streams(nullptr) && !streams(&original));
    static_assert(streamKind("speech-en")==Stream::Buffered && streamKind("speech-multi")==Stream::Cached);
    static_assert(streamKind("speech-realtime")==Stream::Realtime && autoOnly("speech-realtime"));
    static_assert(supportsLanguage("speech-realtime","es") && !supportsLanguage("speech-realtime","hr"));
    for (auto duration:memory::durations) {
        assert(memory::fromSettings(std::to_wstring(duration))==duration);
        assert(memory::valid(duration) && !memory::expired(duration,500,499));
        const uint64_t start=0x1ffffffffULL;
        assert(!memory::expired(duration,start,start+duration*60000ULL-(duration?1:0)));
        assert(memory::expired(duration,start,start+duration*60000ULL)==(duration!=0));
    }
    assert(!memory::expired(0,0,UINT64_MAX) && !memory::valid(999) && !memory::valid(1));
    for (auto malformed:{L"",L"-1",L"30h",L"no",L"00",L"1234"}) assert(memory::fromSettings(malformed)==5);
    std::set<std::string_view> ids,files,hashes;
    for (const auto& m:models) {
        assert(find(m.key)==&m && m.speech() && m.bytes);
        assert(streams(&m)==(&m==find("speech-en") || &m==find("speech-multi") || &m==find("speech-realtime")));
        assert(hasSpeakers(m.key)==(&m==find("speech-multi")));
        assert(ids.insert(m.key).second && files.insert(m.file).second && hashes.insert(m.sha256).second);
        assert(std::string_view(m.sha256).size()==64 && std::string_view(m.revision).size()==40);
        assert(std::string_view(m.file).find_first_of("\\/:")==std::string_view::npos);
        assert(!std::string_view(m.license).empty() && scratchMiB(m.key,true)>0);
        assert(supportsLanguage(m.key,"en") && supportsLanguage(m.key,"auto")!=englishOnly(m.key));
        assert(!supportsLanguage(m.key,"") && !supportsLanguage(m.key,"en ") && !supportsLanguage(m.key,"XX"));
    }
    static_assert(supportsLanguage("speech-ultra","hr") && !supportsLanguage("speech-nano","hr"));
    static_assert(supportsLanguage("speech-turbo","yue") && !supportsLanguage("speech-small","yue"));
    static_assert(supportsLanguage("speech-small","zh") && !supportsLanguage("speech-small","ha "));
    assert(!find("speech") && !find("sotto"));
    auto all=[](auto&){return true;};
    assert(choose("speech-110",all)==find("speech-110"));
    assert(choose("speech8",[](auto& m){return m.bytes<100000000;})==find("speech-tiny"));
    assert(!choose("speech-en",[](auto&){return false;}));

    assert(plainText(nullptr).empty() && plainText(" \t\n ").empty());
    assert(plainText(" \rŽelim\nkavu.\n")=="Želim kavu.");
    SpeakerTurns turns;
    turns.append(3,"Hello");
    turns.append(1,"");
    turns.append(3,"again.");
    turns.append(2,"   Hi!  ");
    turns.append(3,"Coffee?");
    assert(turns.text=="Speaker 1: Hello again.\r\nSpeaker 2: Hi!\r\nSpeaker 1: Coffee?");
    {
        // Speaker IDs refer to the whole recording. The tagged pass is
        // missing the third turn even though the diarizer detected it.
        using namespace timeline;
        TokenWords tokens;
        tokens.append(520,600,local," O");
        tokens.append(520,600,local,"ur");
        tokens.append(640,720,local," te");
        tokens.append(720,800,local,"am.");
        tokens.append(5920,6000,local," ");
        tokens.append(6070,6150,local,"We");
        tokens.append(6150,6210,local,"'ll go!");
        assert(tokens.words.size()==4 && tokens.words[1].start==640 && tokens.words[1].end==800);
        assert(rows(tokens.words)=="520\t-1\tOur team.\n6070\t-1\tWe'll go!\n");
        TokenWords remote;
        remote.append(100,180,unknown," are");
        remote.append(190,260,unknown,"n’t");
        assert(remote.words.front().text=="aren’t" && remote.words.front().speaker==unknown);
        Activity spans={{0,800,3},{2400,3300,3},{1100,2000,1}};
        Words tagged={{100,330,3,"Hello."},{1200,1600,1,"Yes."}};
        Words mix={{110,340,0,"Hello."},{1200,1600,0,"Yes."},{2440,2600,0,"See"},
                   {2650,2750,0,"you"},{2800,3150,0,"tomorrow."}};
        auto result=attribute(mix,spans,tagged);
        assert(result.size()==5 && result.back().speaker==3);
        assert(render(result)=="Speaker 1: Hello.\r\nSpeaker 2: Yes.\r\nSpeaker 1: See you tomorrow.");
        assert(rows(result)=="110\t3\tHello.\n1200\t1\tYes.\n2440\t3\tSee you tomorrow.\n");
        assert(rows({{0,80,local,"Private\\name\twith\nbreaks"}})=="0\t-1\tPrivate\\name with breaks\n");
        assert(render(attribute({},spans,tagged))=="Speaker 1: Hello.\r\nSpeaker 2: Yes.");
        Activity overlap={{0,700,3},{0,700,1}};
        Words both={{100,340,0,"Hello."},{400,480,0,"Maybe?"}};
        auto simultaneous=attribute(both,overlap,tagged);
        assert(simultaneous.front().speaker==3 && simultaneous.back().speaker==unknown);
        assert(render(simultaneous)=="Speaker 1: Hello.\r\nUnclear: Maybe?");
        auto later=attribute({{6000,7000,0,"Still here."}},spans,{});
        assert(later.front().speaker==unknown && render(later)=="Unclear: Still here.");
        assert(rows({{1,20,local,"We"},{30,50,local,"'ll"},{100,200,local,"go."}})=="1\t-1\tWe'll go.\n");
    }
    constexpr size_t limit=28*rate;
    Audio audio(4*limit+1,2048);
    std::fill_n(audio.begin()+24*rate,rate/4,short(0));
    assert(windowLength(audio.data(),limit,limit)==limit);
    assert(windowLength(audio.data(),audio.size(),0)==audio.size());
    const auto cut=windowLength(audio.data(),limit+1,limit);
    assert(cut>=24*rate && cut<24*rate+rate/4);
    size_t offset=0;
    while (offset<audio.size()) {
        auto take=windowLength(audio.data()+offset,audio.size()-offset,limit);
        assert(take && take<=limit && offset+take<=audio.size());
        offset+=take;
    }
    assert(offset==audio.size());
}
