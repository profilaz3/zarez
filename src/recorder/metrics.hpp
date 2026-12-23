#pragma once
#include <algorithm>
#include <chrono>
#include <cstdint>
#include <cstdio>
#include <string>
#include <vector>
#include <cmath>
inline uint64_t nowMs() {
    using namespace std::chrono;
    return duration_cast<milliseconds>(steady_clock::now().time_since_epoch()).count();
}
struct Measure {
    unsigned date=0, time=0, words=0, length=0, recording=0, audio=0, processing=0,
             delay=0, load=0, parts=0, live=0, cpu=0, writingMs=0, writtenAs=0, outputWords=0;
    double wpm() const { return recording?words*60000.0/recording:0; }
    double speed() const { return processing?double(audio)/processing:0; }
};
struct Log {
    std::vector<Measure> rows;
    void add(Measure m) {
        rows.insert(rows.begin(),m);
        if (rows.size()>100) rows.pop_back();
    }
    unsigned percentile(int p) const {
        if (rows.empty()) return 0;
        std::vector<unsigned> v;
        for (auto& r:rows) v.push_back(r.delay);
        std::sort(v.begin(),v.end());
        if (p==50 && !(v.size()%2)) return unsigned((uint64_t(v[v.size()/2])+v[v.size()/2-1])/2);
        return v[(p*v.size()+99)/100-1];
    }
    static constexpr auto path="DictationStats.csv";
    void load() {
        FILE* f=fopen(path,"r");
        if (!f) return;
        char line[320];
        while (rows.size()<100 && fgets(line,sizeof(line),f)) {
            Measure m;
            // Keep the original twelve fields in order for existing logs.
            int fields=sscanf(line,"%u,%u,%u,%u,%u,%u,%u,%u,%u,%u,%u,%u,%u,%u,%u",&m.date,&m.time,
                &m.words,&m.length,&m.recording,&m.audio,&m.processing,&m.delay,&m.load,
                &m.parts,&m.live,&m.cpu,&m.writingMs,&m.writtenAs,&m.outputWords);
            if (fields==12) m.outputWords=m.words;
            if ((fields==12 || fields==15) && m.recording && m.recording<2000000 &&
                m.live<=1 && m.cpu<=1 && m.writtenAs<=3) rows.push_back(m);
        }
        fclose(f);
    }
    bool save() const {
        FILE* f=fopen(path,"w");
        if (!f) return false;
        fputs("Date,Time,Words,Characters,RecordingMs,ProcessedAudioMs,ProcessingMs,FinishDelayMs,LoadMs,Passes,Continuous,CPU,WritingMs,WritingMode,OutputWords\n",f);
        for (auto& m:rows)
            fprintf(f,"%u,%06u,%u,%u,%u,%u,%u,%u,%u,%u,%u,%u,%u,%u,%u\n",m.date,m.time,m.words,m.length,
                m.recording,m.audio,m.processing,m.delay,m.load,m.parts,m.live,m.cpu,
                m.writingMs,m.writtenAs,m.outputWords);
        bool ok=!ferror(f);
        return fclose(f)==0 && ok;
    }
};
