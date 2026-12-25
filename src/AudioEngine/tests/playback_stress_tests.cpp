// Deterministic synthetic playback. No Windows endpoints or clock assumptions.
#include "buffer/ring_buffer.h"
#include "dsp/dynamics.h"
#include "dsp/loudness_leveler.h"
#include "dsp/speaker_filter.h"
#include "dsp/tone_eq.h"
#include <array>
#include <cmath>
#include <cstdio>
#include <limits>
#include <random>
#include <stdexcept>
#include <thread>

using namespace wavesync;

static void check(bool ok, const char* message) {
    if (!ok) throw std::runtime_error(message);
}

static void delay_churn() {
    std::mt19937 random(27);
    RingBuffer q(257, 2, 12);
    float samples[256];
    unsigned next = 1, last = 0;
    for (unsigned block = 0; block < 150000; ++block) {
        if (block % 3 == 0) q.set_delay_frames(random() % 160);
        const unsigned n = random() % 128;
        for (unsigned i = 0; i < n; ++i) {
            samples[2*i] = float(next+i);
            samples[2*i+1] = -samples[2*i];
        }
        const auto written = q.write(samples, n);
        next += written;
        const auto before = q.available_read();
        const auto got = q.read(samples, random() % 128);
        check(got <= before && q.available_read() <= before-got, "phantom frames");
        for (unsigned i = 0; i < got; ++i) {
            const float value = samples[2*i];
            check(value > last && value < next && value == -samples[2*i+1], "replayed or torn audio");
            last = static_cast<unsigned>(value);
        }
    }
    check(last > 1000000 && q.overruns() > 0, "inadequate wraparound coverage");
}

// One capture thread, four independent readers. Complete a fixed transfer
// even on a single-core host. Retry full queues to check every sample.
static void concurrent_playback() {
    constexpr unsigned frames = 1000000;
    RingBuffer a(257,2,0), b(509,2,0), c(1021,2,0), d(4093,2,0);
    std::array<RingBuffer*,4> outputs{&a,&b,&c,&d};
    std::array<std::thread,4> readers;
    for (unsigned j=0; j<readers.size(); ++j) {
        readers[j] = std::thread([&,j] {
            float data[512];
            for (unsigned offset=0; offset<frames;) {
                auto got = outputs[j]->read(data, 71+j*53);
                if (!got) std::this_thread::yield();
                for (unsigned i=0; i<got; ++i) {
                    check(data[i*2] == float(offset+i+1) && data[i*2+1] == -data[i*2], "out of order");
                }
                offset += got;
            }
        });
    }
    for (unsigned offset=0; offset<frames; offset+=128) {
        float data[256];
        const auto n = std::min(128u,frames-offset);
        for (unsigned i=0; i<n; ++i) {
            data[i*2] = float(offset+i+1);
            data[i*2+1] = -data[i*2];
        }
        for (auto* output : outputs) {
            for (unsigned sent=0; sent<n;) {
                const auto wrote = output->write(data+2*sent,n-sent);
                if (!wrote) std::this_thread::yield();
                sent += wrote;
            }
        }
    }
    for (auto& reader : readers) reader.join();
    for (auto* output : outputs) check(output->available_read()==0,"unexpected backlog");
}

static void dsp_chain() {
    dsp::ToneEq eq;
    dsp::SpeakerFilter filter;
    dsp::LoudnessLeveler leveler;
    dsp::Dynamics dynamics;
    std::mt19937 random(28);
    float data[256*8];
    for (auto rate : {8000,44100,48000,96000,192000,384000}) {
        for (auto channels : {1,2,6,8}) {
            for (int block=0; block<4096; ++block) {
                if (block%16==0) {
                    auto band = [&] { return int(random()%13)-6; };
                    eq.configure(rate,channels,{band(),band(),band(),true});
                    filter.configure(rate,channels,random()%501,true);
                    leveler.configure(rate,channels,random()%2);
                    dynamics.configure(rate,channels,random()%3);
                }
                const int n = 1+random()%256;
                for (int i=0; i<n*channels; ++i) data[i] = (int(random()%4097)-2048)/1024.f;
                if (block%23==0) data[0]=std::numeric_limits<float>::quiet_NaN();
                eq.process(data,n);
                filter.process(data,n);
                leveler.process(data,n);
                dynamics.process(data,n);
                for (int i=0; i<n*channels; ++i)
                    check(std::isfinite(data[i]) && std::abs(data[i])<=1, "invalid protected sample");
            }
        }
    }
}

int main() {
    delay_churn();
    concurrent_playback();
    dsp_chain();
    std::puts("Passed 50,000 delay updates, 4 x 1,000,000 concurrent frames, 98,304 DSP blocks");
}
