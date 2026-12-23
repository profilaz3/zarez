#pragma once
#include "Pauses.hpp"
#include "../../recorder/writing/service.hpp"
#include <sstream>
#include <string>

namespace meetings {
struct Selection {
    const assets::Model* model=nullptr;
    bool meeting=false,clean=false,cpu=false;
    std::string language;
    void check() const {
        if (!model || !model->speech() ||
            !speech::supportsLanguage(model->key,language))
            throw std::runtime_error("Choose a compatible speech model and language.");
        if (!writing::localWeights(*model) || !writing::speechRuntime())
            throw std::runtime_error("The speech model is unavailable. Open Models to check the installation.");
    }
};

// The microphone-only operation on Multitalker disables diarization. Its
// timed rows must be plain prose for a solo recording.
inline std::string soloText(const std::string& rows) {
    std::string text,row;
    std::istringstream stream(rows);
    while (std::getline(stream,row)) {
        if (row.empty()) continue;
        auto i=row.rfind('\t');
        if (i==row.npos) throw std::runtime_error("Invalid speech response.");
        if (!text.empty()) text+=' ';
        text+=row.substr(i+1);
    }
    return text;
}

class Transcriber {
    const std::wstring app;
    Selection mode;
    ModelClient client;
    bool loaded=false;
    // Models without speaker separation: one timed row per phrase. -2 marks
    // speech from the call whose speaker is unknown.
    std::string undivided(const Audio& pcm,bool mic) {
        std::string rows;
        for (const auto& piece:phrases(pcm)) {
            const Audio part(pcm.begin()+piece.from,pcm.begin()+piece.to);
            if (!audible(part)) continue;
            const auto text=client.infer(part,mode.clean,mode.language);
            if (!text.empty()) rows+=std::to_string(millis(piece.from))+(mic?"\t-1\t":"\t-2\t")+text+"\n";
        }
        return rows;
    }
    std::string decode(const Samples& output,const Samples& local,size_t from,size_t to) {
        auto process=[&](const Samples& samples,bool mic)->std::string {
            auto pcm=samples.read(from,to);
            if (!audible(pcm)) return {};
            if (!loaded) {
                client.launchSpeech(app,*mode.model,mode.cpu);
                loaded=true;
            }
            const bool speakers=speech::hasSpeakers(mode.model->key);
            if (mode.meeting) return speakers?client.meeting(pcm,mic):undivided(pcm,mic);
            if (speakers) return soloText(client.meeting(pcm,true));
            return client.infer(pcm,mode.clean,mode.language);
        };
        std::string result;
        if (mode.meeting) result=process(output,false);
        result+=process(local,true);
        return result;
    }
public:
    Transcriber(const std::wstring& path,const Selection& selection):app(path),mode(selection) {}
    bool cpu() const { return mode.cpu; }
    bool meeting() const { return mode.meeting; }
    std::string section(const Samples& output,const Samples& local,size_t from,size_t to) {
        for (;;) {
            try { return decode(output,local,from,to); }
            catch (const std::exception&) {
                // Failed calls never commit half of a two-source section.
                // Start with fresh worker state even on a manual retry.
                client.interrupt();
                client.release();
                loaded=false;
                if (mode.cpu) throw;
                mode.cpu=true;
            }
        }
    }
};

// The callback receives a complete section before its samples are freed.
// A failed section stays in memory while the user decides whether to retry.
template<class Progress,class Retry,class Commit>
inline bool transcribeSections(Transcriber& decoder,Samples& output,Samples& local,
                               Progress progress,Retry retry,Commit commit) {
    size_t total=std::max(output.size(),local.size());
    for (size_t pos=0;pos<total;) {
        const size_t end=sectionEnd(output,local,pos,total,decoder.meeting());
        std::string text;
        for (;;) {
            progress(pos,end,total);
            try {
                text=decoder.section(output,local,pos,end);
                break;
            } catch (const std::exception&) {
                if (!retry(pos)) return false;
            }
        }
        commit(pos,end,text);
        output.releaseThrough(end);
        local.releaseThrough(end);
        pos=end;
    }
    return true;
}
} // namespace meetings
