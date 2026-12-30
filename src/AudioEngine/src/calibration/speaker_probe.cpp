#include "../../include/wavesync_engine.h"
#include "render_probe.h"
#include "measurement_window.h"
#include "managed_probe_guard.h"
#include "../capture/loopback_capture.h"
#include "../output/output_device.h"
#include <propidl.h>
#include <cwctype>
#include <array>
#include <vector>
#include <windows.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <ks.h>
#include <ksmedia.h>
#include <algorithm>
#include <chrono>
#include <cstring>
#include <memory>
#include <atomic>

namespace {
template<class T> struct Release {void operator()(T* p)const noexcept{if(p)p->Release();}};
template<class T> using Com=std::unique_ptr<T,Release<T>>;
struct Free {void operator()(void* p)const noexcept{CoTaskMemFree(p);}};
struct Apartment {
    HRESULT hr=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
    ~Apartment(){if(SUCCEEDED(hr))CoUninitialize();}
    bool ok()const{return SUCCEEDED(hr)||hr==RPC_E_CHANGED_MODE;}
};
std::atomic_flag active=ATOMIC_FLAG_INIT;
using namespace wavesync::calibration;
uint64_t now_ticks(){
    LARGE_INTEGER counter{},frequency{};
    if(!QueryPerformanceCounter(&counter)||!QueryPerformanceFrequency(&frequency)||frequency.QuadPart<=0)return 0;
    return static_cast<uint64_t>(static_cast<long double>(counter.QuadPart)*ticks_per_second/frequency.QuadPart);
}
// No default changes or normal-engine state changes. Use the same capture,
// jitter buffer and output renderer as WaveSync, with a temporary single output.
const PROPERTYKEY probe_friendly_name={{0xa45c254e,0xdf1c,0x4efd,{0x80,0x20,0x67,0xd1,0x46,0xa8,0x50,0xe0}},14};
bool cable_name(IMMDevice* dev,bool& recognized){
    recognized=false;
    IPropertyStore* props=nullptr;
    if(FAILED(dev->OpenPropertyStore(STGM_READ,&props)))return false;
    Com<IPropertyStore> store(props);
    PROPVARIANT value;PropVariantInit(&value);
    const auto hr=store->GetValue(probe_friendly_name,&value);
    std::wstring name;
    if(SUCCEEDED(hr)&&value.vt==VT_LPWSTR&&value.pwszVal)name=value.pwszVal;
    PropVariantClear(&value);
    if(name.empty())return false;
    recognized=true;
    std::transform(name.begin(),name.end(),name.begin(),[](wchar_t v){return static_cast<wchar_t>(std::towlower(v));});
    return name.find(L"cable input")!=std::wstring::npos&&name.find(L"vb-audio")!=std::wstring::npos;
}
bool active_endpoint(IMMDevice* dev){
    DWORD state=0;return dev&&SUCCEEDED(dev->GetState(&state))&&state==DEVICE_STATE_ACTIVE;
}
bool default_matches(IMMDeviceEnumerator* e,const wchar_t* id){
    IMMDevice* raw=nullptr;
    if(FAILED(e->GetDefaultAudioEndpoint(eRender,eMultimedia,&raw)))return false;
    Com<IMMDevice> dev(raw);
    LPWSTR actual=nullptr;
    if(FAILED(dev->GetId(&actual)))return false;
    std::unique_ptr<wchar_t,Free> held(actual);
    return actual&&std::wcscmp(actual,id)==0;
}
struct ManagedProbePath{
    wavesync::OutputDevice output;
    wavesync::LoopbackCapture capture;
    Com<IMMDevice> target;
    std::array<float,8192> scratch{};
    unsigned channels=0;
    bool initialized_capture=false;
    ~ManagedProbePath(){
        capture.stop();
        output.stop();
        // LoopbackCapture::initialize calls CoInitializeEx once. We enter
        // this path on an already initialized MTA thread.
        if(initialized_capture)CoUninitialize();
    }
    WaveSyncResult open(IMMDeviceEnumerator* e,IMMDevice* source,const wchar_t* source_id,const wchar_t* target_id){
        if(!target_id||!*target_id||std::wcscmp(source_id,target_id)==0||!default_matches(e,source_id))return WAVESYNC_ERROR_INVALID_ARG;
        bool known=false;
        if(!cable_name(source,known)||!known)return WAVESYNC_ERROR_INVALID_ARG;
        IMMDevice* raw=nullptr;if(FAILED(e->GetDevice(target_id,&raw)))return WAVESYNC_ERROR_NOT_FOUND;
        target.reset(raw);
        if(!active_endpoint(target.get()))return WAVESYNC_ERROR_DISCONNECTED;
        IMMEndpoint* ep=nullptr;
        if(FAILED(target->QueryInterface(__uuidof(IMMEndpoint),reinterpret_cast<void**>(&ep))))return WAVESYNC_ERROR_INVALID_ARG;
        Com<IMMEndpoint> endpoint(ep);EDataFlow flow;
        if(FAILED(endpoint->GetDataFlow(&flow))||flow!=eRender)return WAVESYNC_ERROR_INVALID_ARG;
        if(cable_name(target.get(),known)||!known)return WAVESYNC_ERROR_INVALID_ARG;
        initialized_capture=true;
        auto hr=capture.initialize([this](const float* samples,uint32_t frames){
            if(!samples||!channels)return;
            const auto chunk=static_cast<uint32_t>(scratch.size()/channels);
            while(frames){
                const auto n=std::min(frames,chunk);
                for(size_t i=0;i<size_t(n)*channels;++i)scratch[i]=bounded_probe_input(samples[i]);
                output.write(scratch.data(),n);
                samples+=size_t(n)*channels;frames-=n;
            }
        },source_id);
        if(FAILED(hr))return WAVESYNC_ERROR_AUDIO_CLIENT;
        channels=capture.channels();
        if(!channels||channels>32||capture.sample_rate()<8000||capture.sample_rate()>384000)return WAVESYNC_ERROR_FORMAT;
        hr=output.initialize(target.get(),target_id,channels,capture.sample_rate(),false);
        if(FAILED(hr))return WAVESYNC_ERROR_AUDIO_CLIENT;
        output.set_volume(1.f);output.set_delay_ms(0);
        if(FAILED(output.start()))return WAVESYNC_ERROR_AUDIO_CLIENT;
        if(FAILED(capture.start()))return WAVESYNC_ERROR_AUDIO_CLIENT;
        return WAVESYNC_OK;
    }
    bool valid(IMMDeviceEnumerator* e,IMMDevice* source,const wchar_t* id){
        return active_endpoint(source)&&active_endpoint(target.get())&&default_matches(e,id)&&output.is_running();
    }
};
struct MicCapture {
    Com<IAudioClient> client;
    Com<IAudioCaptureClient> capture;
    unsigned rate=0,ch=0;
    bool floating=false,started=false;
    uint64_t first_qpc=0,first_pos=0;
    std::vector<float> samples;
    ~MicCapture(){if(started)client->Stop();}
    WaveSyncResult open(IMMDeviceEnumerator* e,const wchar_t* id){
        IMMDevice* p=nullptr;if(FAILED(e->GetDevice(id,&p)))return WAVESYNC_ERROR_NOT_FOUND;
        Com<IMMDevice> dev(p);
        DWORD state=0;if(FAILED(dev->GetState(&state))||state!=DEVICE_STATE_ACTIVE)return WAVESYNC_ERROR_DISCONNECTED;
        IMMEndpoint* ep=nullptr;if(FAILED(dev->QueryInterface(__uuidof(IMMEndpoint),reinterpret_cast<void**>(&ep))))return WAVESYNC_ERROR_INVALID_ARG;
        Com<IMMEndpoint> endpoint(ep);EDataFlow flow;
        if(FAILED(endpoint->GetDataFlow(&flow))||flow!=eCapture)return WAVESYNC_ERROR_INVALID_ARG;
        IAudioClient* ac=nullptr;
        if(FAILED(dev->Activate(__uuidof(IAudioClient),CLSCTX_ALL,nullptr,reinterpret_cast<void**>(&ac))))return WAVESYNC_ERROR_AUDIO_CLIENT;
        client.reset(ac);
        WAVEFORMATEX* fmt=nullptr;if(FAILED(client->GetMixFormat(&fmt))||!fmt)return WAVESYNC_ERROR_FORMAT;
        std::unique_ptr<WAVEFORMATEX,Free> format(fmt);
        rate=fmt->nSamplesPerSec;ch=fmt->nChannels;
        floating=fmt->wFormatTag==WAVE_FORMAT_IEEE_FLOAT;
        bool pcm=fmt->wFormatTag==WAVE_FORMAT_PCM;
        if(fmt->wFormatTag==WAVE_FORMAT_EXTENSIBLE&&fmt->cbSize>=22){
            auto* ext=reinterpret_cast<WAVEFORMATEXTENSIBLE*>(fmt);
            floating=ext->SubFormat==KSDATAFORMAT_SUBTYPE_IEEE_FLOAT;
            pcm=ext->SubFormat==KSDATAFORMAT_SUBTYPE_PCM&&ext->Samples.wValidBitsPerSample==16;
        }
        floating=floating&&fmt->wBitsPerSample==32;pcm=pcm&&fmt->wBitsPerSample==16;
        if(rate<8000||rate>384000||ch<1||ch>32||(!floating&&!pcm)||fmt->nBlockAlign!=ch*(floating?4u:2u))return WAVESYNC_ERROR_FORMAT;
        if(FAILED(client->Initialize(AUDCLNT_SHAREMODE_SHARED,0,1000000,0,fmt,nullptr)))return WAVESYNC_ERROR_AUDIO_CLIENT;
        IAudioCaptureClient* raw=nullptr;
        if(FAILED(client->GetService(__uuidof(IAudioCaptureClient),reinterpret_cast<void**>(&raw))))return WAVESYNC_ERROR_AUDIO_CLIENT;
        capture.reset(raw);
        samples.reserve(size_t(rate)*5);
        if(FAILED(client->Start()))return WAVESYNC_ERROR_AUDIO_CLIENT;
        started=true;return WAVESYNC_OK;
    }
    WaveSyncResult drain(){
        // Cap work per call so render replenishment is not starved.
        for(unsigned packet_index=0;packet_index<16;++packet_index){
            UINT32 packet=0;
            if(FAILED(capture->GetNextPacketSize(&packet)))return WAVESYNC_ERROR_AUDIO_CLIENT;
            if(!packet)return WAVESYNC_OK;
            BYTE* bytes=nullptr;UINT32 frames=0;DWORD flags=0;UINT64 pos=0,qpc=0;
            if(FAILED(capture->GetBuffer(&bytes,&frames,&flags,&pos,&qpc)))return WAVESYNC_ERROR_AUDIO_CLIENT;
            bool valid=frames>0&&qpc&&!(flags&AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR)&&
                samples.size()+frames<=size_t(rate)*5;
            if(first_qpc){
                valid=valid&&!(flags&AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY)&&
                    packet_contiguous(first_qpc,qpc,first_pos,pos,samples.size(),rate);
            }else{first_qpc=qpc;first_pos=pos;}
            if(valid){
                if(flags&AUDCLNT_BUFFERFLAGS_SILENT)samples.insert(samples.end(),frames,0.f);
                else if(bytes){
                    // First channel avoids cancellation between microphone array channels.
                    for(UINT32 i=0;i<frames;++i){
                        float v;
                        if(floating)std::memcpy(&v,bytes+size_t(i)*ch*4,4);
                        else{int16_t s;std::memcpy(&s,bytes+size_t(i)*ch*2,2);v=s/32768.f;}
                        if(!std::isfinite(v)||std::abs(v)>=.999f)valid=false;
                        samples.push_back(v);
                    }
                }else valid=false;
            }
            if(FAILED(capture->ReleaseBuffer(frames)))return WAVESYNC_ERROR_AUDIO_CLIENT;
            if(!valid)return WAVESYNC_ERROR_BUFFER;
        }
        return WAVESYNC_OK;
    }
    bool complete(uint64_t marker)const{
        if(!first_qpc||marker<first_qpc)return false;
        return double(samples.size())>=double(marker-first_qpc)*rate/ticks_per_second+
            double(window_samples)*rate/analysis_rate+1;
    }
};
}
static WaveSyncResult run_probe(const wchar_t* id,const wchar_t* mic_id,WaveSyncAcousticReport* report,const wchar_t* target_id=nullptr){
    if(!id||!*id)return WAVESYNC_ERROR_INVALID_ARG;
    if(active.test_and_set())return WAVESYNC_ERROR_ALREADY_RUNNING;
    struct Unlock{~Unlock(){active.clear();}} unlock;
    try{
        Apartment apartment;if(!apartment.ok()||(target_id&&!SUCCEEDED(apartment.hr)))return WAVESYNC_ERROR_COM;
        IMMDeviceEnumerator* er=nullptr;
        if(FAILED(CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,__uuidof(IMMDeviceEnumerator),reinterpret_cast<void**>(&er))))return WAVESYNC_ERROR_COM;
        Com<IMMDeviceEnumerator> enumerator(er);
        IMMDevice* raw=nullptr;if(FAILED(enumerator->GetDevice(id,&raw)))return WAVESYNC_ERROR_NOT_FOUND;
        Com<IMMDevice> dev(raw);
        DWORD state=0;if(FAILED(dev->GetState(&state))||state!=DEVICE_STATE_ACTIVE)return WAVESYNC_ERROR_DISCONNECTED;
        IMMEndpoint* ep=nullptr;if(FAILED(dev->QueryInterface(__uuidof(IMMEndpoint),reinterpret_cast<void**>(&ep))))return WAVESYNC_ERROR_INVALID_ARG;
        Com<IMMEndpoint> endpoint(ep);EDataFlow flow;
        if(FAILED(endpoint->GetDataFlow(&flow))||flow!=eRender)return WAVESYNC_ERROR_INVALID_ARG;
        IAudioClient* ac=nullptr;if(FAILED(dev->Activate(__uuidof(IAudioClient),CLSCTX_ALL,nullptr,reinterpret_cast<void**>(&ac))))return WAVESYNC_ERROR_AUDIO_CLIENT;
        Com<IAudioClient> client(ac);
        WAVEFORMATEX* fmt=nullptr;if(FAILED(client->GetMixFormat(&fmt))||!fmt)return WAVESYNC_ERROR_FORMAT;
        std::unique_ptr<WAVEFORMATEX,Free> format(fmt);
        unsigned rate=fmt->nSamplesPerSec,ch=fmt->nChannels;
        bool floating=fmt->wFormatTag==WAVE_FORMAT_IEEE_FLOAT,pcm=fmt->wFormatTag==WAVE_FORMAT_PCM;
        if(fmt->wFormatTag==WAVE_FORMAT_EXTENSIBLE&&fmt->cbSize>=22){
            auto* ext=reinterpret_cast<WAVEFORMATEXTENSIBLE*>(fmt);
            floating=ext->SubFormat==KSDATAFORMAT_SUBTYPE_IEEE_FLOAT;
            pcm=ext->SubFormat==KSDATAFORMAT_SUBTYPE_PCM&&ext->Samples.wValidBitsPerSample==16;
        }
        floating=floating&&fmt->wBitsPerSample==32;pcm=pcm&&fmt->wBitsPerSample==16;
        if(rate<8000||rate>384000||ch<1||ch>32||(!floating&&!pcm)||fmt->nBlockAlign!=ch*(floating?4u:2u))return WAVESYNC_ERROR_FORMAT;
        // Separate temporary shared render stream, not the normal engine.
        if(FAILED(client->Initialize(AUDCLNT_SHAREMODE_SHARED,0,1000000,0,fmt,nullptr)))return WAVESYNC_ERROR_AUDIO_CLIENT;
        UINT32 capacity=0;if(FAILED(client->GetBufferSize(&capacity))||!capacity||capacity>rate)return WAVESYNC_ERROR_BUFFER;
        IAudioRenderClient* rr=nullptr;if(FAILED(client->GetService(__uuidof(IAudioRenderClient),reinterpret_cast<void**>(&rr))))return WAVESYNC_ERROR_AUDIO_CLIENT;
        Com<IAudioRenderClient> render(rr);
        const uint64_t total=mic_id?uint64_t(rate)*4:rate; // measurement keeps render fed with silence
        uint64_t written=0;
        auto fill=[&](UINT32 n)->HRESULT{
            BYTE* data=nullptr;HRESULT hr=render->GetBuffer(n,&data);if(FAILED(hr))return hr;
            if(!data){render->ReleaseBuffer(n,AUDCLNT_BUFFERFLAGS_SILENT);return E_FAIL;}
            for(UINT32 i=0;i<n;++i){
                float v=wavesync::calibration::render_probe_sample(written+i,rate);
                for(unsigned channel=0;channel<ch;++channel){
                    const size_t sample=size_t(i)*ch+channel;
                    if(floating)std::memcpy(data+sample*4,&v,4);
                    else{int16_t s=static_cast<int16_t>(std::lround(v*32767));std::memcpy(data+sample*2,&s,2);}
                }
            }
            hr=render->ReleaseBuffer(n,0);if(SUCCEEDED(hr))written+=n;return hr;
        };
        if(FAILED(fill(static_cast<UINT32>(std::min<uint64_t>(capacity,total)))))return WAVESYNC_ERROR_AUDIO_CLIENT;
        std::unique_ptr<ManagedProbePath> path;
        if(target_id){
            if(!mic_id||!floating)return WAVESYNC_ERROR_FORMAT;
            path=std::make_unique<ManagedProbePath>();
            auto result=path->open(enumerator.get(),dev.get(),id,target_id);
            if(result!=WAVESYNC_OK)return result;
        }
        MicCapture mic;
        if(mic_id){
            auto result=mic.open(enumerator.get(),mic_id);
            if(result!=WAVESYNC_OK)return result;
            const auto warmup=std::chrono::steady_clock::now()+std::chrono::milliseconds(750);
            while(!mic.first_qpc&&std::chrono::steady_clock::now()<warmup){
                result=mic.drain();if(result!=WAVESYNC_OK)return result;
                if(!mic.first_qpc)Sleep(2);
            }
            if(!mic.first_qpc)return WAVESYNC_ERROR_BUFFER;
        }
        if(path&&!path->valid(enumerator.get(),dev.get(),id))return WAVESYNC_ERROR_DISCONNECTED;
        const auto before=mic_id?now_ticks():0;
        if(FAILED(client->Start()))return WAVESYNC_ERROR_AUDIO_CLIENT;
        struct Stop{IAudioClient* c;~Stop(){c->Stop();}} stop{client.get()};
        const auto after=mic_id?now_ticks():0;
        // Software start marker, not a hardware presentation timestamp.
        if(mic_id&&(!before||after<before||after-before>100000))return WAVESYNC_ERROR_BUFFER;
        const auto marker=before+(after-before)/2+uint64_t(rate/4)*ticks_per_second/rate;
        if(report)report->start_bracket_ms=double(after-before)/10000;
        const auto deadline=std::chrono::steady_clock::now()+std::chrono::seconds(4);
        auto next_route_check=std::chrono::steady_clock::now();
        while(std::chrono::steady_clock::now()<deadline){
            if(path&&std::chrono::steady_clock::now()>=next_route_check){
                if(!path->valid(enumerator.get(),dev.get(),id))return WAVESYNC_ERROR_DISCONNECTED;
                next_route_check=std::chrono::steady_clock::now()+std::chrono::milliseconds(100);
            }
            UINT32 padding=0;
            if(FAILED(client->GetCurrentPadding(&padding))||padding>capacity)return WAVESYNC_ERROR_AUDIO_CLIENT;
            if(mic_id){
                auto result=mic.drain();if(result!=WAVESYNC_OK)return result;
                if(mic.complete(marker)){
                    if(FAILED(mic.client->Stop()))return WAVESYNC_ERROR_AUDIO_CLIENT;
                    mic.started=false;
                    if(FAILED(client->Stop()))return WAVESYNC_ERROR_AUDIO_CLIENT;
                    if(path){
                        if(!path->valid(enumerator.get(),dev.get(),id)||path->capture.frames_captured()==0||path->output.overruns()!=0)return WAVESYNC_ERROR_BUFFER;
                        path.reset();
                    }
                    auto window=aligned_window(mic.samples,mic.rate,mic.first_qpc,marker);
                    if(!window)return WAVESYNC_ERROR_BUFFER;
                    auto found=detect(*window,0,max_lag_samples);
                    if(!found)return WAVESYNC_OK; // valid capture, no reliable chirp
                    report->accepted=1;
                    report->lag_samples=found->lag_samples;
                    report->score=found->score;
                    report->competing_score=found->competing_score;
                    return WAVESYNC_OK;
                }
            }
            if(written==total&&padding==0){if(mic_id)return WAVESYNC_ERROR_BUFFER;Sleep(300);return WAVESYNC_OK;}
            if(written<total&&padding==0)return WAVESYNC_ERROR_BUFFER;
            const auto n=static_cast<UINT32>(std::min<uint64_t>(capacity-padding,total-written));
            if(n&&FAILED(fill(n)))return WAVESYNC_ERROR_AUDIO_CLIENT;
            Sleep(2);
        }
        return WAVESYNC_ERROR_BUFFER;
    }catch(...){return WAVESYNC_ERROR_UNKNOWN;}
}

WAVESYNC_API WaveSyncResult wavesync_test_speaker(const wchar_t* id){
    return run_probe(id,nullptr,nullptr);
}
WAVESYNC_API WaveSyncResult wavesync_measure_speaker(const wchar_t* speaker,const wchar_t* microphone,WaveSyncAcousticReport* report){
    if(!microphone||!*microphone||!report)return WAVESYNC_ERROR_INVALID_ARG;
    *report={};
    return run_probe(speaker,microphone,report);
}

WAVESYNC_API WaveSyncResult wavesync_measure_managed_path(const wchar_t* source,const wchar_t* speaker,const wchar_t* microphone,WaveSyncAcousticReport* report){
    if(!source||!*source||!speaker||!*speaker||!microphone||!*microphone||!report)return WAVESYNC_ERROR_INVALID_ARG;
    *report={};
    return run_probe(source,microphone,report,speaker);
}
