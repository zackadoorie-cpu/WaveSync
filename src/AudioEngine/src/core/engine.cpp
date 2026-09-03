/**
 * Engine — Core orchestrator implementation.
 * 
 * Manages the complete audio pipeline lifecycle:
 *   Init → Enumerate → Select Outputs → Start → [Running] → Stop → Destroy
 */

#include "engine.h"
#include <cstring>
#include <algorithm>

namespace wavesync {

Engine::Engine() = default;

Engine::~Engine() {
    stop();
    device_manager_.shutdown();
}

WaveSyncResult Engine::initialize() {
    std::lock_guard<std::mutex> lock(mutex_);

    if (initialized_) return WAVESYNC_OK;

    HRESULT hr = device_manager_.initialize();
    if (FAILED(hr)) {
        return WAVESYNC_ERROR_COM;
    }

    device_manager_.set_event_callback([this](DeviceEventType type, const std::wstring& id) {
        on_device_event(type, id);
    });

    initialized_ = true;
    return WAVESYNC_OK;
}

WaveSyncResult Engine::start() {
    std::lock_guard<std::mutex> lock(mutex_);

    if (!initialized_) return WAVESYNC_ERROR_COM;
    if (running_.load(std::memory_order_acquire)) return WAVESYNC_ERROR_ALREADY_RUNNING;

    if (selected_devices_.empty()) {
        return WAVESYNC_ERROR_INVALID_ARG; // No output devices selected
    }

    // Initialize loopback capture with audio broadcast callback
    capture_ = std::make_unique<LoopbackCapture>();
    HRESULT hr = capture_->initialize([this](const float* data, uint32_t frames) {
        for (auto& entry : outputs_) {
            entry.device->write(data, frames);
        }
    });
    if (FAILED(hr)) {
        capture_.reset();
        return WAVESYNC_ERROR_AUDIO_CLIENT;
    }

    uint32_t cap_channels = capture_->channels();
    uint32_t cap_rate = capture_->sample_rate();
    std::wstring default_id = device_manager_.get_default_device_id();

    // Initialize output devices
    // Note: If a selected device is the default Windows audio endpoint, Windows is ALREADY
    // playing the audio natively to that endpoint! Re-rendering loopback audio into the default
    // endpoint causes an acoustic/digital feedback loop that sounds like a repeating stutter.
    outputs_.clear();
    for (const auto& sel : selected_devices_) {
        if (!default_id.empty() && sel.id == default_id) {
            // Default endpoint already plays the source audio directly — skip re-rendering to prevent feedback loop
            continue;
        }

        IMMDevice* mm_device = nullptr;
        hr = device_manager_.get_device(sel.id, &mm_device);
        if (FAILED(hr) || !mm_device) {
            continue; // Skip unavailable devices
        }

        auto output = std::make_unique<OutputDevice>();
        hr = output->initialize(mm_device, sel.id, cap_channels, cap_rate);
        mm_device->Release();

        if (SUCCEEDED(hr)) {
            output->set_volume(sel.volume);
            output->set_delay_ms(sel.delay_ms);
            OutputEntry entry;
            entry.device_id = sel.id;
            entry.device = std::move(output);
            outputs_.push_back(std::move(entry));
        }
    }

    // Start capture
    hr = capture_->start();
    if (FAILED(hr)) {
        outputs_.clear();
        capture_.reset();
        return WAVESYNC_ERROR_AUDIO_CLIENT;
    }

    // Start all secondary output devices
    for (auto& entry : outputs_) {
        hr = entry.device->start();
        if (FAILED(hr)) {
            // Log but continue — other outputs may still work
        }
    }

    running_.store(true, std::memory_order_release);
    return WAVESYNC_OK;
}

WaveSyncResult Engine::stop() {
    std::lock_guard<std::mutex> lock(mutex_);

    if (!running_.load(std::memory_order_acquire)) {
        return WAVESYNC_OK; // Already stopped, not an error
    }

    // Stop all outputs first
    for (auto& entry : outputs_) {
        entry.device->stop();
    }
    outputs_.clear();

    // Stop capture
    if (capture_) {
        capture_->stop();
        capture_.reset();
    }

    running_.store(false, std::memory_order_release);
    return WAVESYNC_OK;
}

WaveSyncResult Engine::get_devices(WaveSyncDeviceInfo* devices, int32_t capacity, int32_t* out_count) {
    if (!devices || capacity <= 0 || !out_count) return WAVESYNC_ERROR_INVALID_ARG;
    if (!initialized_) return WAVESYNC_ERROR_COM;

    auto device_list = device_manager_.get_devices();
    int32_t count = std::min(static_cast<int32_t>(device_list.size()), capacity);

    for (int32_t i = 0; i < count; ++i) {
        const auto& dev = device_list[i];

        // Convert wide strings to UTF-8
        std::string id_utf8 = wide_to_utf8(dev.id);
        std::string name_utf8 = wide_to_utf8(dev.name);

        // Copy to fixed-size C buffers
        std::memset(&devices[i], 0, sizeof(WaveSyncDeviceInfo));
        strncpy(devices[i].id, id_utf8.c_str(), sizeof(devices[i].id) - 1);
        strncpy(devices[i].name, name_utf8.c_str(), sizeof(devices[i].name) - 1);
        devices[i].is_default = dev.is_default ? 1 : 0;
        devices[i].is_active = dev.is_active ? 1 : 0;
        devices[i].supports_render = dev.supports_render ? 1 : 0;
    }

    *out_count = count;
    return WAVESYNC_OK;
}

WaveSyncResult Engine::refresh_devices() {
    if (!initialized_) return WAVESYNC_ERROR_COM;

    HRESULT hr = device_manager_.refresh_devices();
    return SUCCEEDED(hr) ? WAVESYNC_OK : WAVESYNC_ERROR_COM;
}

WaveSyncResult Engine::add_output(const char* device_id) {
    if (!device_id) return WAVESYNC_ERROR_INVALID_ARG;

    std::lock_guard<std::mutex> lock(mutex_);

    std::wstring wid = utf8_to_wide(device_id);

    // Check if already selected
    for (const auto& sel : selected_devices_) {
        if (sel.id == wid) return WAVESYNC_OK; // Already added
    }

    // Verify device exists
    if (!device_manager_.is_device_available(wid)) {
        return WAVESYNC_ERROR_NOT_FOUND;
    }

    selected_devices_.push_back({wid, 1.0f});
    return WAVESYNC_OK;
}

WaveSyncResult Engine::remove_output(const char* device_id) {
    if (!device_id) return WAVESYNC_ERROR_INVALID_ARG;

    std::lock_guard<std::mutex> lock(mutex_);

    std::wstring wid = utf8_to_wide(device_id);

    auto it = std::find_if(selected_devices_.begin(), selected_devices_.end(),
        [&wid](const SelectedDevice& s) { return s.id == wid; });
    if (it == selected_devices_.end()) {
        return WAVESYNC_ERROR_NOT_FOUND;
    }

    selected_devices_.erase(it);

    // If running, also stop the output device
    auto out_it = std::find_if(outputs_.begin(), outputs_.end(),
        [&wid](const OutputEntry& e) { return e.device_id == wid; });
    if (out_it != outputs_.end()) {
        out_it->device->stop();
        outputs_.erase(out_it);
    }

    return WAVESYNC_OK;
}

WaveSyncResult Engine::set_volume(const char* device_id, float volume) {
    if (!device_id) return WAVESYNC_ERROR_INVALID_ARG;

    std::lock_guard<std::mutex> lock(mutex_);

    std::wstring wid = utf8_to_wide(device_id);
    bool found = false;

    // Update in selected devices list
    for (auto& sel : selected_devices_) {
        if (sel.id == wid) {
            sel.volume = volume;
            found = true;
            break;
        }
    }

    // Also update running output device if present
    OutputDevice* output = find_output(wid);
    if (output) {
        output->set_volume(volume);
        found = true;
    }

    return found ? WAVESYNC_OK : WAVESYNC_ERROR_NOT_FOUND;
}

WaveSyncResult Engine::set_delay(const char* device_id, uint32_t delay_ms) {
    if (!device_id) return WAVESYNC_ERROR_INVALID_ARG;

    std::lock_guard<std::mutex> lock(mutex_);

    std::wstring wid = utf8_to_wide(device_id);
    bool found = false;

    // Update in selected devices list
    for (auto& sel : selected_devices_) {
        if (sel.id == wid) {
            sel.delay_ms = delay_ms;
            found = true;
            break;
        }
    }

    // Also update running output device if present
    OutputDevice* output = find_output(wid);
    if (output) {
        output->set_delay_ms(delay_ms);
        found = true;
    }

    return found ? WAVESYNC_OK : WAVESYNC_ERROR_NOT_FOUND;
}

WaveSyncResult Engine::get_delay(const char* device_id, uint32_t* out_delay_ms) {
    if (!device_id || !out_delay_ms) return WAVESYNC_ERROR_INVALID_ARG;

    std::lock_guard<std::mutex> lock(mutex_);

    std::wstring wid = utf8_to_wide(device_id);

    // Check running output
    OutputDevice* output = find_output(wid);
    if (output) {
        *out_delay_ms = output->get_delay_ms();
        return WAVESYNC_OK;
    }

    // Check selected list
    for (const auto& sel : selected_devices_) {
        if (sel.id == wid) {
            *out_delay_ms = sel.delay_ms;
            return WAVESYNC_OK;
        }
    }

    return WAVESYNC_ERROR_NOT_FOUND;
}

WaveSyncResult Engine::get_status(WaveSyncEngineStatus* status) {
    if (!status) return WAVESYNC_ERROR_INVALID_ARG;

    std::lock_guard<std::mutex> lock(mutex_);

    std::memset(status, 0, sizeof(WaveSyncEngineStatus));
    status->is_running = running_.load(std::memory_order_acquire) ? 1 : 0;

    if (capture_) {
        status->capture_sample_rate = static_cast<int32_t>(capture_->sample_rate());
        status->capture_channels = static_cast<int32_t>(capture_->channels());
        status->frames_captured = capture_->frames_captured();
    }

    status->output_count = static_cast<int32_t>(outputs_.size());

    // Sum up underruns and overruns
    uint64_t total_underruns = 0;
    for (const auto& entry : outputs_) {
        total_underruns += entry.device->underruns();
    }
    status->buffer_underruns = total_underruns;

    return WAVESYNC_OK;
}

// ── Utility functions ──────────────────────────────────────────

OutputDevice* Engine::find_output(const std::wstring& device_id) {
    for (auto& entry : outputs_) {
        if (entry.device_id == device_id) {
            return entry.device.get();
        }
    }
    return nullptr;
}

std::wstring Engine::utf8_to_wide(const char* str) {
    if (!str || !*str) return L"";

    int len = MultiByteToWideChar(CP_UTF8, 0, str, -1, nullptr, 0);
    if (len <= 0) return L"";

    std::wstring result(len - 1, L'\0');
    MultiByteToWideChar(CP_UTF8, 0, str, -1, &result[0], len);
    return result;
}

std::string Engine::wide_to_utf8(const std::wstring& wstr) {
    if (wstr.empty()) return "";

    int len = WideCharToMultiByte(CP_UTF8, 0, wstr.c_str(), -1, nullptr, 0, nullptr, nullptr);
    if (len <= 0) return "";

    std::string result(len - 1, '\0');
    WideCharToMultiByte(CP_UTF8, 0, wstr.c_str(), -1, &result[0], len, nullptr, nullptr);
    return result;
}

void Engine::on_device_event(DeviceEventType type, const std::wstring& device_id) {
    std::lock_guard<std::mutex> lock(mutex_);

    // 1. Device Removed or State Changed
    if (type == DeviceEventType::Removed || type == DeviceEventType::StateChanged) {
        bool is_active = device_manager_.is_device_available(device_id);
        if (!is_active) {
            // Disconnected: stop its pipeline safely without affecting other speakers
            auto it = std::find_if(outputs_.begin(), outputs_.end(),
                [&device_id](const OutputEntry& e) { return e.device_id == device_id; });
            if (it != outputs_.end()) {
                it->device->stop();
                outputs_.erase(it);
            }
        } else if (running_.load(std::memory_order_acquire)) {
            // Reconnected: check if this device was selected by the user
            auto sel_it = std::find_if(selected_devices_.begin(), selected_devices_.end(),
                [&device_id](const SelectedDevice& s) { return s.id == device_id; });

            std::wstring default_id = device_manager_.get_default_device_id();
            if (sel_it != selected_devices_.end() && device_id != default_id) {
                auto out_it = std::find_if(outputs_.begin(), outputs_.end(),
                    [&device_id](const OutputEntry& e) { return e.device_id == device_id; });
                if (out_it == outputs_.end() && capture_) {
                    // Auto-reconnect: re-activate IMMDevice and resume playing
                    IMMDevice* mm_device = nullptr;
                    if (SUCCEEDED(device_manager_.get_device(device_id, &mm_device)) && mm_device) {
                        auto output = std::make_unique<OutputDevice>();
                        if (SUCCEEDED(output->initialize(mm_device, device_id, capture_->channels(), capture_->sample_rate()))) {
                            output->set_volume(sel_it->volume);
                            output->set_delay_ms(sel_it->delay_ms);
                            if (SUCCEEDED(output->start())) {
                                OutputEntry entry;
                                entry.device_id = device_id;
                                entry.device = std::move(output);
                                outputs_.push_back(std::move(entry));
                            }
                        }
                        mm_device->Release();
                    }
                }
            }
        }
    }

    // 2. Default Device Changed (e.g. user plugged in/unplugged headphones)
    if (type == DeviceEventType::DefaultChanged) {
        if (running_.load(std::memory_order_acquire) && capture_) {
            std::wstring new_default = device_manager_.get_default_device_id();

            // Re-point loopback capture to the new default endpoint seamlessly
            capture_->stop();
            capture_ = std::make_unique<LoopbackCapture>();
            HRESULT hr = capture_->initialize([this](const float* data, uint32_t frames) {
                for (auto& entry : outputs_) {
                    entry.device->write(data, frames);
                }
            });
            if (SUCCEEDED(hr)) {
                capture_->start();
            }

            // Remove new default from outputs_ to avoid feedback loop
            auto it = std::find_if(outputs_.begin(), outputs_.end(),
                [&new_default](const OutputEntry& e) { return e.device_id == new_default; });
            if (it != outputs_.end()) {
                it->device->stop();
                outputs_.erase(it);
            }
        }
    }

    // 3. Notify external C ABI subscriber (C# UI / CLI)
    if (external_event_callback_) {
        std::string utf8_id = wide_to_utf8(device_id);
        int32_t event_code = static_cast<int32_t>(type);
        external_event_callback_(utf8_id.c_str(), event_code);
    }
}

} // namespace wavesync
