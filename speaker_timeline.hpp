#pragma once
#include "speech_text.hpp"
#include <cstdint>
#include <string_view>

namespace timeline {
using Time=std::int64_t;
struct Span { Time start,end; int speaker; };
struct Word { Time start,end; int speaker; std::string text; };
using Words=std::vector<Word>;
using Activity=std::vector<Span>;
constexpr int local=-1;   // An independent microphone track, never a voice identity.
constexpr int unknown=0;  // No confident association with a speaker.
constexpr Time grace=480; // Short gaps at diarization boundaries, in milliseconds.

inline bool earlier(const Word& left,const Word& right) { return left.start<right.start; }

// Cache-aware Multitalker provides timed token pieces even at finalize.
// Its decoded spaces mark word boundaries. Keep the first piece's time
// for speaker attribution and attach punctuation to the preceding word.
struct TokenWords {
    Words words;
    bool boundary=true;
    void append(Time start,Time end,int speaker,std::string_view piece) {
        for (auto c:piece) {
            if (static_cast<unsigned char>(c)<=32) { boundary=true;continue; }
            if (boundary) words.push_back({start,std::max(start,end),speaker,{}});
            auto& word=words.back();
            word.end=std::max(word.end,end);
            word.text+=c;
            boundary=false;
        }
    }
};

// The model emits spans in speaker order. The speaker-conditioned pass
// can skip a returning speaker even though the diarizer saw the turn.
// Use its activity timeline to label an independent pass over the mix.
// Keep every word, including ones whose speaker cannot be determined.
inline Words attribute(Words mix,Activity spans,Words conditioned) {
    std::stable_sort(conditioned.begin(),conditioned.end(),earlier);
    if (mix.empty()) return conditioned;
    std::stable_sort(mix.begin(),mix.end(),earlier);
    if (spans.empty()) return conditioned.size()>=mix.size()?conditioned:mix;
    std::sort(spans.begin(),spans.end(),[](const Span& a,const Span& b){return a.start<b.start;});
    size_t first=0;
    for (auto& word:mix) {
        // The end of a sentence can extend across a silence to the next
        // speaker. Anchor a word near its onset instead of the midpoint.
        const Time anchor=word.start+std::clamp<Time>((word.end-word.start)/2,0,80);
        while (first<spans.size() && spans[first].end+grace<anchor) ++first;
        Time best=grace+1;
        int id=unknown;
        for (size_t i=first;i<spans.size() && spans[i].start<=anchor+grace;++i) {
            const auto& span=spans[i];
            if (span.speaker<=0 || span.end<=span.start) continue;
            Time distance=std::max<Time>({0,span.start-anchor,anchor-span.end});
            if (distance<best) { id=span.speaker;best=distance; }
            else if (distance==best && distance<=grace && id!=span.speaker) id=unknown;
        }
        if (!id) {
            // During crosstalk only trust a matching word close in time.
            auto it=std::lower_bound(conditioned.begin(),conditioned.end(),word.start-grace,
                [](const Word& w,Time t){return w.start<t;});
            for (;it!=conditioned.end() && it->start<=word.start+grace;++it) {
                if (word.text!=it->text) continue;
                if (id && id!=it->speaker) {id=unknown;break;}
                id=it->speaker;
            }
        }
        word.speaker=id;
    }
    return mix;
}

inline void appendWord(std::string& text,const std::string& value) {
    if (value.empty()) return;
    if (!text.empty() && value.find_first_of(".,?!:;%'")!=0 &&
        value.compare(0,3,"’")!=0 && text.back()!='(') text+=' ';
    text+=value;
}

// A turn is kept separate for each track so simultaneous speech does
// not alternate one word at a time between different speakers.
inline Words turns(const Words& words) {
    Words result;
    for (const auto& w:words) {
        if (w.text.empty()) continue;
        if (result.empty() || result.back().speaker!=w.speaker || w.start-result.back().end>1700)
            result.push_back(w);
        else {
            auto& turn=result.back();
            turn.end=std::max(turn.end,w.end);
            appendWord(turn.text,w.text);
        }
    }
    return result;
}

inline std::string render(const Words& words) {
    speech::SpeakerTurns labels;
    for (const auto& line:turns(words)) labels.append(line.speaker,line.text.c_str());
    return labels.text;
}

// UTF-8 on the existing, bounded speech-worker response pipe. Engine
// text has already passed plainText(). No labels or audio on argv.
inline std::string rows(const Words& words) {
    std::string out;
    for (const auto& w:turns(words)) {
        out+=std::to_string(std::max<Time>(0,w.start))+'\t'+std::to_string(w.speaker)+'\t';
        out+=speech::plainText(w.text.c_str())+'\n';
    }
    return out;
}
} // namespace timeline
