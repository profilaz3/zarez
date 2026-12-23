#pragma once
#include "audio.hpp"
#include <algorithm>
#include <chrono>
#include <condition_variable>
#include <cstdint>
#include <deque>
#include <mutex>
#include <utility>

namespace live {
struct Update {
    speech::Delta text;
    bool boundary=false;
};

// One producer on the recorder thread and a single inference thread for
// the lifetime of the dictation. Even silence reaches the same decoder.
// The UI never waits for the decoder or owns its cache.
class Session {
    static constexpr size_t packet=rate*160/1000;
    // A quiet period can complete an isolated command or the last word
    // before Stop. It never cuts audio or initiates a recognition pass.
    static constexpr size_t settleSamples=rate*1280/1000;
    // Decoder silence alone is insufficient. It can be waiting for the
    // next token in the middle of a word or a longer spoken instruction.
    static bool quiet(const Audio& samples) {
        uint64_t energy=0;
        for (int n:samples) energy+=n*n;
        return energy<=samples.size()*400ULL*400;
    }
    std::mutex lock;
    std::condition_variable ready;
    std::deque<short> input;
    std::deque<Update> output;
    bool closing=false,cancelled=false;
    bool read(Audio& block,bool& final) {
        std::unique_lock<std::mutex> guard(lock);
        ready.wait(guard,[&]{return closing || cancelled || input.size()>=packet;});
        if (cancelled) return false;
        auto size=std::min(packet,input.size());
        block.assign(input.begin(),input.begin()+size);
        input.erase(input.begin(),input.begin()+size);
        final=closing && input.empty();
        return true;
    }
public:
    // Written by the worker. Read only after joining.
    unsigned processing=0,updates=0;
    size_t samples=0;
    void clear() {
        input.clear(); output.clear();
        cancelled=closing=false;
        processing=updates=0; samples=0;
    }
    void push(Audio& added,bool end=false) {
        {
            std::lock_guard<std::mutex> guard(lock);
            if (!cancelled && !closing) {
                input.insert(input.end(),added.begin(),added.end());
                closing=end;
            }
        }
        added.clear();
        ready.notify_one();
    }
    void cancel() {
        {
            std::lock_guard<std::mutex> guard(lock);
            cancelled=true;
            input.clear(); output.clear();
        }
        ready.notify_one();
    }
    std::deque<Update> take() {
        std::deque<Update> out;
        std::lock_guard<std::mutex> guard(lock);
        output.swap(out);
        return out;
    }
    unsigned backlogSeconds() {
        std::lock_guard<std::mutex> guard(lock);
        return unsigned(input.size()/rate);
    }
    template<typename Client> void run(Client& client) {
        using namespace std::chrono;
        auto start=steady_clock::now();
        client.beginStream();
        auto cost=steady_clock::now()-start;
        Audio block;
        size_t unchanged=0,lowLevel=0;
        std::string previousPreview;
        bool final=false,hasText=false;
        while (read(block,final)) {
            start=steady_clock::now();
            auto next=client.stream(block,final);
            cost+=steady_clock::now()-start;
            samples+=block.size();
            bool changed=!next.stable.empty() || previousPreview!=next.preview;
            previousPreview=next.preview;
            unchanged=changed?0:unchanged+block.size();
            lowLevel=quiet(block)?lowLevel+block.size():0;
            if (!next.stable.empty()) { hasText=true; ++updates; }
            const bool boundary=final || (hasText && next.preview.empty() && unchanged>=settleSamples && lowLevel>=packet*3);
            if (boundary) hasText=false;
            if (boundary || changed) {
                std::lock_guard<std::mutex> guard(lock);
                if (!cancelled) output.push_back({std::move(next),boundary});
            }
            if (final) break;
        }
        if (!final) client.resetStream();
        processing=unsigned(duration_cast<milliseconds>(cost).count());
    }
};
} // namespace live
