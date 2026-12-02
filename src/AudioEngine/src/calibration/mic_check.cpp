#include "../../include/wavesync_engine.h"
#include "mic_metrics.h"
#include <windows.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <ks.h>
#include <ksmedia.h>
#include <propidl.h>
#include <algorithm>
#include <chrono>
#include <cstring>
#include <cwchar>
#include <memory>

namespace {
template<class T> struct Release {void operator()(T* p) const noexcept {if(p)p->Release();}};
template<class T> using Com=std::unique_ptr<T,Release<T>>;
struct Free {void operator()(void* p) const noexcept {CoTaskMemFree(p);}};
struct Apartment {
    HRESULT hr=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
    ~Apartment(){if(SUCCEEDED(hr))CoUninitialize();}
    bool ok() const{return SUCCEEDED(hr)||hr==RPC_E_CHANGED_MODE;}
};
Com<IMMDeviceEnumerator> enumerator(){
    IMMDeviceEnumerator* p=nullptr;
    if(FAILED(CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,__uuidof(IMMDeviceEnumerator),reinterpret_cast<void**>(&p))))return {};
    return Com<IMMDeviceEnumerator>(p);
}
template<size_t N> bool copy_wide(uint16_t (&dest)[N],const wchar_t* s){
    if(!s||std::wcslen(s)>=N)return false;
    for(size_t i=0;i<=std::wcslen(s);++i)dest[i]=static_cast<uint16_t>(s[i]);
    return true;
}
const PROPERTYKEY friendly_name={{0xa45c254e,0xdf1c,0x4efd,{0x80,0x20,0x67,0xd1,0x46,0xa8,0x50,0xe0}},14};
}
WAVESYNC_API WaveSyncResult wavesync_list_microphones(WaveSyncMicInfo* items,int32_t capacity,int32_t* count){
    if(!items||!count||capacity<1||capacity>64)return WAVESYNC_ERROR_INVALID_ARG;
    *count=0;
    try{
        Apartment apartment;if(!apartment.ok())return WAVESYNC_ERROR_COM;
        auto e=enumerator();if(!e)return WAVESYNC_ERROR_COM;
        IMMDeviceCollection* raw=nullptr;
        if(FAILED(e->EnumAudioEndpoints(eCapture,DEVICE_STATE_ACTIVE,&raw)))return WAVESYNC_ERROR_AUDIO_CLIENT;
        Com<IMMDeviceCollection> list(raw);
        UINT n=0;if(FAILED(list->GetCount(&n)))return WAVESYNC_ERROR_AUDIO_CLIENT;
        for(UINT i=0;i<n&&*count<capacity;++i){
            IMMDevice* p=nullptr;if(FAILED(list->Item(i,&p)))continue;
            Com<IMMDevice> dev(p);
            LPWSTR id=nullptr;if(FAILED(dev->GetId(&id)))continue;
            std::unique_ptr<wchar_t,Free> held_id(id);
            WaveSyncMicInfo row{};
            if(!copy_wide(row.id,id))continue;
            IPropertyStore* props=nullptr;
            if(SUCCEEDED(dev->OpenPropertyStore(STGM_READ,&props))){
                Com<IPropertyStore> store(props);
                PROPVARIANT value;PropVariantInit(&value);
                if(SUCCEEDED(store->GetValue(friendly_name,&value))&&value.vt==VT_LPWSTR)
                    copy_wide(row.name,value.pwszVal);
                PropVariantClear(&value);
            }
            if(!row.name[0])copy_wide(row.name,L"Unnamed recording endpoint");
            items[(*count)++]=row;
        }
        return WAVESYNC_OK;
    }catch(...){return WAVESYNC_ERROR_UNKNOWN;}
}
WAVESYNC_API WaveSyncResult wavesync_check_microphone(const wchar_t* id,WaveSyncMicReport* report){
    if(!id||!*id||!report)return WAVESYNC_ERROR_INVALID_ARG;
    *report={};
    try{
        Apartment apartment;if(!apartment.ok())return WAVESYNC_ERROR_COM;
        auto e=enumerator();if(!e)return WAVESYNC_ERROR_COM;
        IMMDevice* p=nullptr;if(FAILED(e->GetDevice(id,&p)))return WAVESYNC_ERROR_NOT_FOUND;
        Com<IMMDevice> dev(p);
        DWORD state=0;if(FAILED(dev->GetState(&state))||state!=DEVICE_STATE_ACTIVE)return WAVESYNC_ERROR_DISCONNECTED;
        IMMEndpoint* ep=nullptr;if(FAILED(dev->QueryInterface(__uuidof(IMMEndpoint),reinterpret_cast<void**>(&ep))))return WAVESYNC_ERROR_INVALID_ARG;
        Com<IMMEndpoint> endpoint(ep);EDataFlow flow;
        if(FAILED(endpoint->GetDataFlow(&flow))||flow!=eCapture)return WAVESYNC_ERROR_INVALID_ARG;
        IAudioClient* raw=nullptr;
        if(FAILED(dev->Activate(__uuidof(IAudioClient),CLSCTX_ALL,nullptr,reinterpret_cast<void**>(&raw))))return WAVESYNC_ERROR_AUDIO_CLIENT;
        Com<IAudioClient> client(raw);
        WAVEFORMATEX* fmt=nullptr;if(FAILED(client->GetMixFormat(&fmt))||!fmt)return WAVESYNC_ERROR_FORMAT;
        std::unique_ptr<WAVEFORMATEX,Free> format(fmt);
        const unsigned rate=fmt->nSamplesPerSec,ch=fmt->nChannels;
        bool floating=fmt->wFormatTag==WAVE_FORMAT_IEEE_FLOAT;
        bool pcm=fmt->wFormatTag==WAVE_FORMAT_PCM;
        if(fmt->wFormatTag==WAVE_FORMAT_EXTENSIBLE&&fmt->cbSize>=22){
            auto* ext=reinterpret_cast<WAVEFORMATEXTENSIBLE*>(fmt);
            floating=ext->SubFormat==KSDATAFORMAT_SUBTYPE_IEEE_FLOAT;
            pcm=ext->SubFormat==KSDATAFORMAT_SUBTYPE_PCM&&ext->Samples.wValidBitsPerSample==16;
        }
        floating=floating&&fmt->wBitsPerSample==32;
        pcm=pcm&&fmt->wBitsPerSample==16;
        if(rate<8000||rate>384000||ch<1||ch>32||(!floating&&!pcm)||fmt->nBlockAlign!=ch*(floating?4u:2u))
            return WAVESYNC_ERROR_FORMAT;
        if(FAILED(client->Initialize(AUDCLNT_SHAREMODE_SHARED,0,1000000,0,fmt,nullptr)))return WAVESYNC_ERROR_AUDIO_CLIENT;
        IAudioCaptureClient* capture_raw=nullptr;
        if(FAILED(client->GetService(__uuidof(IAudioCaptureClient),reinterpret_cast<void**>(&capture_raw))))return WAVESYNC_ERROR_AUDIO_CLIENT;
        Com<IAudioCaptureClient> capture(capture_raw);
        if(FAILED(client->Start()))return WAVESYNC_ERROR_AUDIO_CLIENT;
        struct Stop{IAudioClient* c;~Stop(){c->Stop();}} stop{client.get()};
        wavesync::calibration::MicMetrics metrics;
        uint64_t previous_qpc=0,previous_position=0;
        bool previous=false;
        unsigned timestamp_errors=0,discontinuities=0;
        const auto deadline=std::chrono::steady_clock::now()+std::chrono::seconds(3);
        const uint64_t target=rate*2ull;
        while(metrics.frames<target&&std::chrono::steady_clock::now()<deadline){
            UINT32 packet=0;
            if(FAILED(capture->GetNextPacketSize(&packet)))return WAVESYNC_ERROR_AUDIO_CLIENT;
            if(!packet){Sleep(5);continue;}
            BYTE* bytes=nullptr;UINT32 frames=0;DWORD flags=0;UINT64 pos=0,qpc=0;
            if(FAILED(capture->GetBuffer(&bytes,&frames,&flags,&pos,&qpc)))return WAVESYNC_ERROR_AUDIO_CLIENT;
            if((flags&AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR)||!qpc||(previous&&(qpc<=previous_qpc||pos<previous_position)))++timestamp_errors;
            if(previous&&(flags&AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY))++discontinuities;
            previous=true;previous_qpc=qpc;previous_position=pos;
            const unsigned n=static_cast<unsigned>(std::min<uint64_t>(frames,target-metrics.frames));
            if(flags&AUDCLNT_BUFFERFLAGS_SILENT)metrics.silence(n,ch);
            else if(bytes){
                for(size_t i=0;i<size_t(n)*ch;++i){
                    float v;
                    if(floating)std::memcpy(&v,bytes+4*i,4);
                    else{int16_t s;std::memcpy(&s,bytes+2*i,2);v=s/32768.f;}
                    metrics.add(v);
                }
                metrics.frames+=n;
            }else ++discontinuities;
            if(FAILED(capture->ReleaseBuffer(frames)))return WAVESYNC_ERROR_AUDIO_CLIENT;
        }
        report->sample_rate=rate;report->channels=ch;report->frames=metrics.frames;
        report->rms=metrics.rms();report->peak=metrics.peak;
        report->clipped=metrics.clipped;report->invalid=metrics.invalid;
        report->timestamp_errors=timestamp_errors;report->discontinuities=discontinuities;
        return metrics.frames>=target?WAVESYNC_OK:WAVESYNC_ERROR_BUFFER;
    }catch(...){return WAVESYNC_ERROR_UNKNOWN;}
}
