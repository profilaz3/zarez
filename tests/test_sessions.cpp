#include "windows/meetings/SessionAudio.hpp"
#include "windows/meetings/SpeechChunks.hpp"
#include <cassert>
#include <iostream>
using namespace meetings;

static void checkClock() {
    const auto second=ticksPerSecond;
    Clock time(20*second);
    assert(asSamples(time.elapsed(19*second))==0);
    assert(asSamples(time.elapsed(21*second))==rate);
    time.pause(24*second);
    assert(time.paused() && time.elapsed(400*second)==4*second);
    time.pause(420*second);
    time.resume(450*second);
    assert(!time.paused() && time.offset()==4*second && time.origin()==450*second);
    assert(time.elapsed(451*second)==5*second);
    time.pause(455*second);
    time.resume(490*second);
    assert(asSamples(time.elapsed(491*second))==rate*10);
    assert(asSamples(time.elapsed(100000*second))==sampleLimit);
}

static void checkTimeline() {
    Samples local,output;
    std::vector<short> fixture(3*rate);
    for (size_t i=0;i<fixture.size();++i) fixture[i]=short(i%30001);
    local.silenceTo(rate+1);
    local.append(fixture.data(),fixture.size());
    assert(local.read(rate+1,4*rate+1)==fixture);
    assert(local.read(0,3)==Audio(3));
    assert(local.at(7*rate)==0);
    local.releaseThrough(2*rate+4);
    assert(local.at(2*rate+5)==fixture[rate+4]);
    local.releaseThrough(4*rate+1);
    assert(local.read(4*rate+1,5*rate).empty());
    assert(!audible({0,30,-30})&&audible({-32768,0}));
    // One quiet source is insufficient. Do not cut the other while it speaks.
    Audio loud(rate*3,29000);
    output.silenceTo(172*rate);
    output.append(loud.data(),loud.size());
    output.silenceTo(176*rate);
    output.append(loud.data(),loud.size());
    output.silenceTo(220*rate);
    Samples second;
    second.silenceTo(176*rate);
    second.append(loud.data(),loud.size());
    second.append(loud.data(),loud.size());
    const auto split=sectionEnd(output,second,0,220*rate,false);
    assert(split>175*rate&&split<176*rate);
    assert(sectionEnd(output,second,0,190*rate,true)==190*rate);
    assert(sectionEnd(output,second,0,180*rate,false)==180*rate);
    assert(sectionEnd(output,second,0,180*rate+1,false)<=150*rate+1);
}

static void checkLimit(bool meeting) {
    Samples local,output;
    const short pulse=3123;
    local.append(&pulse,1);
    local.silenceTo(sampleLimit-1);
    local.append(&pulse,1);
    local.append(&pulse,1);
    assert(local.size()==sampleLimit && local.at(sampleLimit-1)==pulse);
    size_t seconds=meeting?previewSeconds:180;
    size_t last=0,count=0,markers=0;
    while (last<sampleLimit) {
        auto end=sectionEnd(output,local,last,sampleLimit,meeting);
        assert(end>last && end<=sampleLimit && end-last<=seconds*rate);
        auto clip=local.read(last,end);
        assert(clip.size()==end-last);
        markers+=std::count(clip.begin(),clip.end(),pulse);
        local.releaseThrough(end);
        last=end;++count;
    }
    assert(millis(last)==7200000 && markers==2 && count==sessionSeconds/seconds);
    std::cout<<(meeting?"Meeting":"Dictation")<<" timeline, "<<count<<" sections, "
             <<last<<" samples, two endpoint markers preserved.\n";
}
static void checkTranslation() {
    Samples mic;
    SpeechChunks chunks;
    std::vector<Audio> delivered;
    auto receive=[&](Audio block){delivered.push_back(std::move(block));};
    auto input=[&](short sample,int count) {
        Audio block(511,sample);
        while (count>0) {
            auto n=std::min(count,511);
            mic.append(block.data(),n);
            count-=n;
            chunks.feed(mic,false,receive);
        }
    };
    input(0,rate*6);input(1500,rate/20);input(0,rate*2);
    assert(delivered.empty()); // brief clicks and quiet pages
    input(1000,rate*2);input(0,rate/3);input(900,rate/2);
    assert(delivered.empty()); // a short pause stays in the sentence
    input(0,rate);
    assert(delivered.size()==1);
    assert(std::count(delivered[0].begin(),delivered[0].end(),1000)==rate*2);
    assert(std::count(delivered[0].begin(),delivered[0].end(),900)==rate/2);
    input(2000,rate*29+79);
    assert(delivered.size()==3); // upper limit even without any pauses
    chunks.feed(mic,true,receive);
    chunks.feed(mic,true,receive);
    assert(delivered.size()==4 && delivered.back().back()==2000);
    size_t counted=0;
    for (const auto& clip:delivered) counted+=std::count(clip.begin(),clip.end(),2000);
    assert(counted==rate*29+79); // no missing or duplicated samples at Stop
    std::cout<<"Live phrase boundaries, silence, long speech and final flush passed.\n";
}
int main() {
    checkTranslation();
    checkClock();
    checkTimeline();
    checkLimit(true);
    checkLimit(false);
}
