#include "../../include/wavesync_engine.h"
#include "render_probe.h"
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
}
WAVESYNC_API WaveSyncResult wavesync_test_speaker(const wchar_t* id){
    if(!id||!*id)return WAVESYNC_ERROR_INVALID_ARG;
    if(active.test_and_set())return WAVESYNC_ERROR_ALREADY_RUNNING;
    struct Unlock{~Unlock(){active.clear();}} unlock;
    try{
        Apartment apartment;if(!apartment.ok())return WAVESYNC_ERROR_COM;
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
        const uint64_t total=rate; // 1 second, including silence after chirp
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
        if(FAILED(client->Start()))return WAVESYNC_ERROR_AUDIO_CLIENT;
        struct Stop{IAudioClient* c;~Stop(){c->Stop();}} stop{client.get()};
        const auto deadline=std::chrono::steady_clock::now()+std::chrono::seconds(4);
        while(std::chrono::steady_clock::now()<deadline){
            UINT32 padding=0;
            if(FAILED(client->GetCurrentPadding(&padding))||padding>capacity)return WAVESYNC_ERROR_AUDIO_CLIENT;
            if(written==total&&padding==0){Sleep(300);return WAVESYNC_OK;}
            if(written<total&&padding==0)return WAVESYNC_ERROR_BUFFER;
            const auto n=static_cast<UINT32>(std::min<uint64_t>(capacity-padding,total-written));
            if(n&&FAILED(fill(n)))return WAVESYNC_ERROR_AUDIO_CLIENT;
            Sleep(2);
        }
        return WAVESYNC_ERROR_BUFFER;
    }catch(...){return WAVESYNC_ERROR_UNKNOWN;}
}
