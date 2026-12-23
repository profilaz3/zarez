// Backup, playback file and media import for recordings. No model or device.
#define NOMINMAX
#include "windows/meetings/AudioFiles.hpp"
#include "windows/meetings/Pauses.hpp"
#include <cmath>
#include <iostream>
using namespace meetings;

#define CHECK(x) do { if (!(x)) { std::cerr<<"Failed: " #x " line "<<__LINE__<<"\n"; return 1; } } while (0)

static Audio tone(size_t ms,int level) {
    Audio pcm(ms*rate/1000);
    for (size_t i=0;i<pcm.size();++i) pcm[i]=short(level*std::sin(double(i)*.2));
    return pcm;
}
static void add(Audio& to,const Audio& part) { to.insert(to.end(),part.begin(),part.end()); }

static int phraseTest() {
    Audio pcm=tone(1000,5);
    add(pcm,tone(2000,6000));
    add(pcm,tone(900,5));
    add(pcm,tone(1500,4000));
    add(pcm,tone(300,5)); // Too short to split.
    add(pcm,tone(700,4000));
    add(pcm,tone(1000,5));
    const auto rows=phrases(pcm);
    CHECK(rows.size()==2);
    CHECK(millis(rows[0].from)>=800 && millis(rows[0].from)<=1000 && millis(rows[0].to)>=3000);
    CHECK(rows[1].from>=rows[0].to && millis(rows[1].from)>=3700 && millis(rows[1].from)<=3900);
    CHECK(phrases(Audio(rate*5)).empty() && phrases({}).empty());
    const auto steady=phrases(tone(70000,6000));
    CHECK(steady.size()>=3 && steady.front().from==0 && steady.back().to==size_t(70*rate));
    for (size_t i=0;i<steady.size();++i) {
        CHECK(steady[i].to-steady[i].from<=size_t(28*rate));
        CHECK(!i || steady[i].from<=steady[i-1].to);
    }
    return 0;
}
static int fileTest(const std::wstring& dir) {
    const auto speech=tone(9000,7000),mic=tone(4000,2000);
    Samples output,local;
    {
        Spool a(dir+L"\\output.pcm",true),b(dir+L"\\mic.pcm",true);
        output.append(speech.data(),speech.size()/2);
        a.follow(output);
        output.append(speech.data()+speech.size()/2,speech.size()-speech.size()/2);
        a.follow(output);
        local.append(mic.data(),mic.size());
        b.follow(local);
        CHECK(a.healthy() && b.healthy());
    }
    Samples back;
    loadPcm(dir+L"\\output.pcm",back);
    CHECK(back.read(0,back.size())==speech);
    CHECK(!Spool(dir+L"\\missing\\x.pcm",true).healthy() && Spool(L"",false).healthy());
    CHECK(keepAudio(dir));
    removeSpool(dir);
    CHECK(GetFileAttributesW((dir+L"\\output.pcm").c_str())==INVALID_FILE_ATTRIBUTES);
    CHECK(keepAudio(dir)); // Only the finished WAV is left.
    File wave(dir+L"\\audio.wav",false);
    CHECK(wave.size()==44+speech.size()*2);
    Audio samples(speech.size());
    CHECK(wave.rewind(44) && wave.read(samples.data(),samples.size()*2)==samples.size()*2);
    CHECK(samples==mix(speech,mic) && samples[100]==short(speech[100]+mic[100]));
    return 0;
}
int main(int argc,char** argv) {
    CoInitializeEx(nullptr,COINIT_MULTITHREADED);
    wchar_t temp[MAX_PATH];
    GetTempPathW(MAX_PATH,temp);
    const std::wstring dir=std::wstring(temp)+L"zarez-audio-test-"+std::to_wstring(GetCurrentProcessId());
    CreateDirectoryW(dir.c_str(),nullptr);
    int failed=phraseTest() || fileTest(dir);
    // A file given on the command line must decode to about its length.
    for (int i=1;!failed && i+1<argc;i+=2) try {
        Samples imported;
        const std::string name=argv[i];
        importMedia(std::wstring(name.begin(),name.end()),imported,[](size_t,unsigned long long){return true;});
        const auto wanted=std::stoul(argv[i+1]),got=(unsigned long)(millis(imported.size()));
        std::cout<<name<<": "<<got<<" ms\n";
        failed|=got+200<wanted || got>wanted+200 || !audible(imported.read(0,imported.size()));
    } catch (const std::exception& e) { std::cerr<<argv[i]<<": "<<e.what()<<"\n";failed=1; }
    DeleteFileW((dir+L"\\audio.wav").c_str());
    RemoveDirectoryW(dir.c_str());
    if (!failed) std::cout<<"Phrase splitting, audio backup and playback file tests passed.\n";
    return failed;
}
