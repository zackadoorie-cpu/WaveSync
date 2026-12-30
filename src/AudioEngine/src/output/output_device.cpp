/**
 * Output Device — WASAPI render implementation with Dedicated Buffer & Jitter Control
 */

#include "output_device.h"
#include <avrt.h>
#include <algorithm>
#include <cstring>

#ifndef AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM
#define AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM 0x80000000
#endif
#ifndef AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY
#define AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY 0x08000000
#endif

namespace wavesync {

OutputDevice::OutputDevice() = default;

OutputDevice::~OutputDevice() {
    stop();
}

HRESULT OutputDevice::initialize(
    IMMDevice* device,
    const std::wstring& device_id,
    uint32_t capture_channels,
    uint32_t capture_sample_rate, bool request_rate_adjust
) {
    if (!device) return E_POINTER;
    if (capture_channels == 0 || capture_sample_rate == 0) return E_INVALIDARG;

    device_id_ = device_id;
    rate_adjust_enabled_=false;

    auto activate_client = [&]() -> HRESULT {
        if (audio_client_) {
            audio_client_->Release();
            audio_client_ = nullptr;
        }
        return device->Activate(
            __uuidof(IAudioClient),
            CLSCTX_ALL,
            nullptr,
            reinterpret_cast<void**>(&audio_client_)
        );
    };

    HRESULT hr = activate_client();
    if (FAILED(hr) || !audio_client_) return hr;

    // Normalize to the capture pipeline format (float32). WASAPI converts to the
    // device mix format via AUTOCONVERTPCM so every output shares one layout.
    sample_rate_ = capture_sample_rate;
    channels_ = capture_channels;
    bits_per_sample_ = 32;
    is_float_ = true;

    WAVEFORMATEX desired{};
    desired.wFormatTag = WAVE_FORMAT_IEEE_FLOAT;
    desired.nChannels = static_cast<WORD>(channels_);
    desired.nSamplesPerSec = sample_rate_;
    desired.wBitsPerSample = 32;
    desired.nBlockAlign = static_cast<WORD>(channels_ * sizeof(float));
    desired.nAvgBytesPerSec = sample_rate_ * desired.nBlockAlign;
    desired.cbSize = 0;

    uint32_t preroll = (sample_rate_ * 50) / 1000;
    if (preroll < 480) preroll = 480;
    buffer_ = std::make_unique<RingBuffer>(sample_rate_, channels_, preroll);

    render_event_ = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    if (!render_event_) {
        return E_FAIL;
    }

    REFERENCE_TIME buffer_duration = 200000; // 20ms in 100ns units
    const DWORD normal_flags=AUDCLNT_STREAMFLAGS_EVENTCALLBACK |
        AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
    // RATEADJUST is opt-in. If the endpoint rejects it, recreate the client
    // and try the original format/flags before the existing mix fallback.
    if(request_rate_adjust) {
        hr=audio_client_->Initialize(AUDCLNT_SHAREMODE_SHARED,normal_flags|0x00100000u,
            buffer_duration,0,&desired,nullptr);
        rate_adjust_enabled_=SUCCEEDED(hr);
        if(FAILED(hr)){
            hr=activate_client();
            if(FAILED(hr)||!audio_client_)return hr;
        }
    }
    if(!rate_adjust_enabled_)
        hr=audio_client_->Initialize(AUDCLNT_SHAREMODE_SHARED,normal_flags,buffer_duration,0,&desired,nullptr);

    // Fallback: recreate client and use device mix format when rates already match
    if (FAILED(hr)) {
        WAVEFORMATEX* mix_format = nullptr;

        hr = activate_client();
        if (FAILED(hr) || !audio_client_) return hr;

        hr = audio_client_->GetMixFormat(&mix_format);
        if (FAILED(hr) || !mix_format) return hr;

        sample_rate_ = mix_format->nSamplesPerSec;
        channels_ = mix_format->nChannels;
        bits_per_sample_ = mix_format->wBitsPerSample;

        is_float_ = false;
        if (mix_format->wFormatTag == WAVE_FORMAT_IEEE_FLOAT) {
            is_float_ = true;
        } else if (mix_format->wFormatTag == WAVE_FORMAT_EXTENSIBLE) {
            auto* ex = reinterpret_cast<WAVEFORMATEXTENSIBLE*>(mix_format);
            if (ex->SubFormat == KSDATAFORMAT_SUBTYPE_IEEE_FLOAT) {
                is_float_ = true;
            }
        }

        if (channels_ != capture_channels || sample_rate_ != capture_sample_rate) {
            CoTaskMemFree(mix_format);
            return AUDCLNT_E_UNSUPPORTED_FORMAT;
        }

        preroll = (sample_rate_ * 50) / 1000;
        if (preroll < 480) preroll = 480;
        buffer_ = std::make_unique<RingBuffer>(sample_rate_, channels_, preroll);

        hr = audio_client_->Initialize(
            AUDCLNT_SHAREMODE_SHARED,
            AUDCLNT_STREAMFLAGS_EVENTCALLBACK,
            buffer_duration,
            0,
            mix_format,
            nullptr
        );
        CoTaskMemFree(mix_format);
        if (FAILED(hr)) return hr;
    }

    hr = audio_client_->SetEventHandle(render_event_);
    if (FAILED(hr)) return hr;

    hr = audio_client_->GetBufferSize(&buffer_frames_);
    if (FAILED(hr)) return hr;

    hr = audio_client_->GetService(
        __uuidof(IAudioRenderClient),
        reinterpret_cast<void**>(&render_client_)
    );
    if (FAILED(hr)) return hr;

    return S_OK;
}

HRESULT OutputDevice::start() {
    if (running_.load(std::memory_order_acquire)) return S_OK;
    if (!audio_client_ || !render_client_ || !render_event_) return E_FAIL;

    if (buffer_) {
        buffer_->reset();
        uint32_t delay_ms = delay_ms_.load(std::memory_order_relaxed);
        if (delay_ms > 0) {
            uint32_t delay_frames = (sample_rate_ * delay_ms) / 1000;
            buffer_->set_delay_frames(delay_frames);
        }
    }

    should_stop_.store(false, std::memory_order_release);

    // Pre-fill WASAPI buffer with silence so the hardware starts playing cleanly
    BYTE* initial_buffer = nullptr;
    HRESULT hr = render_client_->GetBuffer(buffer_frames_, &initial_buffer);
    if (SUCCEEDED(hr)) {
        render_client_->ReleaseBuffer(buffer_frames_, AUDCLNT_BUFFERFLAGS_SILENT);
    }

    hr = audio_client_->Start();
    if (FAILED(hr)) return hr;

    running_.store(true, std::memory_order_release);
    render_thread_ = std::thread(&OutputDevice::render_thread_func, this);

    return S_OK;
}

void OutputDevice::stop() {
    should_stop_.store(true, std::memory_order_release);

    if (render_event_) {
        SetEvent(render_event_);
    }

    if (render_thread_.joinable()) {
        render_thread_.join();
    }

    running_.store(false, std::memory_order_release);

    if (audio_client_) {
        audio_client_->Stop();
    }

    if (render_client_) {
        render_client_->Release();
        render_client_ = nullptr;
    }

    if (audio_client_) {
        audio_client_->Release();
        audio_client_ = nullptr;
    }

    if (render_event_) {
        CloseHandle(render_event_);
        render_event_ = nullptr;
    }

    // A capture callback can still own an older output snapshot. Its
    // final write must not race a reset. start() resets before use and
    // destruction reclaims storage after the last snapshot goes away.
}

HRESULT OutputDevice::set_rate_ppm(int32_t ppm) {
    if(!rate_adjust_enabled_||!audio_client_||!is_running()||ppm < -250||ppm > 250)return E_INVALIDARG;
    IAudioClockAdjustment* adjust=nullptr;
    auto hr=audio_client_->GetService(__uuidof(IAudioClockAdjustment),reinterpret_cast<void**>(&adjust));
    if(FAILED(hr)||!adjust)return FAILED(hr)?hr:E_FAIL;
    // Microsoft's API requires a non-real-time caller; acquire/release the
    // interface on that same control thread, never on the render thread.
    hr=adjust->SetSampleRate(static_cast<float>(sample_rate_*(1.0+ppm/1000000.0)));
    adjust->Release();
    return hr;
}

void OutputDevice::set_volume(float volume) {
    volume_.store(std::clamp(volume, 0.0f, 1.0f), std::memory_order_release);
}

void OutputDevice::set_leveling(bool enabled) noexcept {
    leveling_.store(enabled, std::memory_order_release);
}

void OutputDevice::set_dynamics(uint32_t mode) noexcept {
    dynamics_mode_.store(std::min(mode, 2u), std::memory_order_release);
}

void OutputDevice::set_eq(dsp::ToneSettings settings) noexcept {
    eq_config_.store(settings.pack(), std::memory_order_release);
}

void OutputDevice::set_filter(uint32_t cutoff_hz, bool protect) noexcept {
    filter_config_.store(std::min(cutoff_hz, 500u) | (protect ? 0x10000u : 0u), std::memory_order_release);
}

void OutputDevice::set_delay_ms(uint32_t delay_ms) {
    delay_ms = std::clamp(delay_ms, 0u, 500u);
    delay_ms_.store(delay_ms, std::memory_order_release);
    if (buffer_) {
        uint32_t delay_frames = (sample_rate_ * delay_ms) / 1000;
        buffer_->set_delay_frames(delay_frames);
    }
}

void OutputDevice::write(const float* data, uint32_t frame_count) {
    if (buffer_ && running_.load(std::memory_order_relaxed)) {
        buffer_->write(data, frame_count);
    }
}

uint64_t OutputDevice::overruns() const {
    return buffer_ ? buffer_->overruns() : 0;
}

void OutputDevice::render_thread_func() {
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);

    DWORD task_index = 0;
    HANDLE avrt_handle = AvSetMmThreadCharacteristicsW(L"Audio", &task_index);

    std::vector<float> read_buffer(buffer_frames_ * channels_ + 1024, 0.0f);

    dsp::SpeakerFilter filter;
    dsp::ToneEq eq;
    dsp::Dynamics dynamics;
    dsp::LoudnessLeveler leveler;
    bool applied_leveling = false;
    uint32_t applied_dynamics = 0;
    uint32_t applied_eq = dsp::ToneSettings{}.pack();
    uint32_t applied_filter = 0;
    const bool filter_supported = sample_rate_ >= 8000 && sample_rate_ <= 384000 && channels_ > 0 && channels_ <= 32;

    while (!should_stop_.load(std::memory_order_acquire)) {
        DWORD wait_result = WaitForSingleObject(render_event_, 100);

        if (should_stop_.load(std::memory_order_acquire)) break;
        if (wait_result != WAIT_OBJECT_0) continue;

        UINT32 padding = 0;
        HRESULT hr = audio_client_->GetCurrentPadding(&padding);
        if (hr == AUDCLNT_E_DEVICE_INVALIDATED) break;
        if (FAILED(hr) || padding > buffer_frames_) continue;

        UINT32 frames_needed = buffer_frames_ - padding;
        if (frames_needed == 0) continue;

        BYTE* render_data = nullptr;
        hr = render_client_->GetBuffer(frames_needed, &render_data);
        if (hr == AUDCLNT_E_DEVICE_INVALIDATED) break;
        if (FAILED(hr)) continue;

        ReadState read_state;
        const auto frames_read = buffer_->read(read_buffer.data(), frames_needed, &read_state);
        if (read_state == ReadState::Starved)
            underruns_.fetch_add(1, std::memory_order_relaxed);

        if (frames_read == 0) {
            filter.reset();
            eq.reset();
            dynamics.reset();
            // Keep the slow level estimate through short render underruns.
            render_client_->ReleaseBuffer(frames_needed, AUDCLNT_BUFFERFLAGS_SILENT);
            continue;
        }

        // Only the render thread owns the filter history. Configuration is one atomic word.
        const uint32_t requested = filter_config_.load(std::memory_order_acquire);
        if (filter_supported && requested != applied_filter) {
            filter.configure(sample_rate_, channels_, requested & 0xffffu, (requested & 0x10000u) != 0);
            applied_filter = requested;
        }
        const uint32_t requested_eq = eq_config_.load(std::memory_order_acquire);
        if (filter_supported && requested_eq != applied_eq) {
            eq.configure(sample_rate_, channels_, dsp::ToneSettings::unpack(requested_eq));
            applied_eq = requested_eq;
        }
        if (filter_supported) eq.process(read_buffer.data(), frames_read);
        if (filter_supported && applied_filter != 0)
            filter.process(read_buffer.data(), frames_read);

        const bool requested_leveling = leveling_.load(std::memory_order_acquire);
        if (filter_supported && requested_leveling != applied_leveling) {
            leveler.configure(sample_rate_, channels_, requested_leveling);
            applied_leveling = requested_leveling;
        }
        if (filter_supported && applied_leveling) leveler.process(read_buffer.data(), frames_read);

        const uint32_t requested_dynamics = dynamics_mode_.load(std::memory_order_acquire);
        if (filter_supported && requested_dynamics != applied_dynamics) {
            dynamics.configure(sample_rate_, channels_, requested_dynamics);
            applied_dynamics = requested_dynamics;
        }
        if (filter_supported && applied_dynamics != 0)
            dynamics.process(read_buffer.data(), frames_read);

        float vol = volume_.load(std::memory_order_relaxed);

        if (is_float_) {
            float* out = reinterpret_cast<float*>(render_data);
            uint32_t copy_samples = frames_read * channels_;

            if (vol >= 0.999f) {
                std::memcpy(out, read_buffer.data(), copy_samples * sizeof(float));
            } else if (vol <= 0.001f) {
                std::memset(out, 0, copy_samples * sizeof(float));
            } else {
                for (uint32_t i = 0; i < copy_samples; ++i) {
                    out[i] = read_buffer[i] * vol;
                }
            }

            if (frames_read < frames_needed) {
                uint32_t remain_samples = (frames_needed - frames_read) * channels_;
                std::memset(out + copy_samples, 0, remain_samples * sizeof(float));
            }
        } else if (bits_per_sample_ == 16) {
            int16_t* out = reinterpret_cast<int16_t*>(render_data);
            uint32_t copy_samples = frames_read * channels_;

            for (uint32_t i = 0; i < copy_samples; ++i) {
                float sample = read_buffer[i] * vol;
                sample = std::clamp(sample, -1.0f, 1.0f);
                out[i] = static_cast<int16_t>(sample * 32767.0f);
            }

            if (frames_read < frames_needed) {
                uint32_t remain_samples = (frames_needed - frames_read) * channels_;
                std::memset(out + copy_samples, 0, remain_samples * sizeof(int16_t));
            }
        } else {
            std::memset(render_data, 0, frames_needed * channels_ * (bits_per_sample_ / 8));
        }

        render_client_->ReleaseBuffer(frames_needed, 0);
    }

    if (avrt_handle) {
        AvRevertMmThreadCharacteristics(avrt_handle);
    }

    running_.store(false, std::memory_order_release);
    CoUninitialize();
}

} // namespace wavesync
