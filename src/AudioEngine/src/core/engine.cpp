/**
 * Engine — Core orchestrator implementation.
 */

#include "engine.h"
#include <cstring>
#include <algorithm>
#include <cmath>

namespace wavesync {

Engine::Engine() = default;

Engine::~Engine() {
    stop();
    device_manager_.shutdown();
}

void Engine::publish_outputs_locked() {
    auto snap = std::make_shared<OutputDeviceList>();
    snap->reserve(outputs_.size());
    for (auto& entry : outputs_) {
        snap->push_back(entry.device);
    }
    published_outputs_.store(std::move(snap), std::memory_order_release);
}

void Engine::fanout_audio(const float* data, uint32_t frames) {
    auto snap = published_outputs_.load(std::memory_order_acquire);
    if (!snap) return;
    for (auto& device : *snap) {
        if (device) {
            device->write(data, frames);
        }
    }
}

WaveSyncResult Engine::activate_output_locked(const SelectedDevice& sel, uint32_t channels, uint32_t rate) {
    std::wstring default_id = device_manager_.get_default_device_id();
    if (!default_id.empty() && sel.id == default_id) {
        return WAVESYNC_OK; // Default plays natively — skip to avoid feedback
    }

    for (const auto& entry : outputs_) {
        if (entry.device_id == sel.id) {
            return WAVESYNC_OK; // Already active
        }
    }

    IMMDevice* mm_device = nullptr;
    HRESULT hr = device_manager_.get_device(sel.id, &mm_device);
    if (FAILED(hr) || !mm_device) {
        return WAVESYNC_ERROR_NOT_FOUND;
    }

    auto output = std::make_shared<OutputDevice>();
    hr = output->initialize(mm_device, sel.id, channels, rate);
    mm_device->Release();
    if (FAILED(hr)) {
        return (hr == AUDCLNT_E_UNSUPPORTED_FORMAT) ? WAVESYNC_ERROR_FORMAT : WAVESYNC_ERROR_AUDIO_CLIENT;
    }

    output->set_volume(sel.volume);
    output->set_delay_ms(sel.delay_ms);
    hr = output->start();
    if (FAILED(hr)) {
        return WAVESYNC_ERROR_AUDIO_CLIENT;
    }

    OutputEntry entry;
    entry.device_id = sel.id;
    entry.device = std::move(output);
    outputs_.push_back(std::move(entry));
    publish_outputs_locked();
    return WAVESYNC_OK;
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

    published_outputs_.store(std::make_shared<OutputDeviceList>(), std::memory_order_release);
    initialized_ = true;
    return WAVESYNC_OK;
}

WaveSyncResult Engine::start() {
    std::lock_guard<std::mutex> lock(mutex_);

    if (!initialized_) return WAVESYNC_ERROR_COM;
    if (running_.load(std::memory_order_acquire)) return WAVESYNC_ERROR_ALREADY_RUNNING;

    if (selected_devices_.empty()) {
        return WAVESYNC_ERROR_INVALID_ARG;
    }

    capture_ = std::make_unique<LoopbackCapture>();
    HRESULT hr = capture_->initialize([this](const float* data, uint32_t frames) {
        fanout_audio(data, frames);
    });
    if (FAILED(hr)) {
        capture_.reset();
        return (hr == AUDCLNT_E_UNSUPPORTED_FORMAT) ? WAVESYNC_ERROR_FORMAT : WAVESYNC_ERROR_AUDIO_CLIENT;
    }

    uint32_t cap_channels = capture_->channels();
    uint32_t cap_rate = capture_->sample_rate();
    std::wstring default_id = device_manager_.get_default_device_id();

    outputs_.clear();
    publish_outputs_locked();

    for (const auto& sel : selected_devices_) {
        if (!default_id.empty() && sel.id == default_id) {
            continue;
        }

        IMMDevice* mm_device = nullptr;
        hr = device_manager_.get_device(sel.id, &mm_device);
        if (FAILED(hr) || !mm_device) {
            continue;
        }

        auto output = std::make_shared<OutputDevice>();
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

    publish_outputs_locked();

    hr = capture_->start();
    if (FAILED(hr)) {
        outputs_.clear();
        publish_outputs_locked();
        capture_.reset();
        return WAVESYNC_ERROR_AUDIO_CLIENT;
    }

    for (auto& entry : outputs_) {
        entry.device->start();
    }

    running_.store(true, std::memory_order_release);
    return WAVESYNC_OK;
}

WaveSyncResult Engine::stop() {
    std::lock_guard<std::mutex> lock(mutex_);

    if (!running_.load(std::memory_order_acquire)) {
        selected_devices_.clear();
        return WAVESYNC_OK;
    }

    // Drop capture first so fan-out cannot touch devices being stopped.
    if (capture_) {
        capture_->stop();
        capture_.reset();
    }

    auto dying = outputs_;
    outputs_.clear();
    publish_outputs_locked();

    for (auto& entry : dying) {
        if (entry.device) {
            entry.device->stop();
        }
    }

    selected_devices_.clear();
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

        std::string id_utf8 = wide_to_utf8(dev.id);
        std::string name_utf8 = wide_to_utf8(dev.name);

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

    for (const auto& sel : selected_devices_) {
        if (sel.id == wid) {
            if (running_.load(std::memory_order_acquire) && capture_) {
                SelectedDevice existing = sel;
                return activate_output_locked(existing, capture_->channels(), capture_->sample_rate());
            }
            return WAVESYNC_OK;
        }
    }

    if (!device_manager_.is_device_available(wid)) {
        return WAVESYNC_ERROR_NOT_FOUND;
    }

    SelectedDevice sel{wid, 1.0f, 0};
    selected_devices_.push_back(sel);

    if (running_.load(std::memory_order_acquire) && capture_) {
        return activate_output_locked(sel, capture_->channels(), capture_->sample_rate());
    }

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

    auto out_it = std::find_if(outputs_.begin(), outputs_.end(),
        [&wid](const OutputEntry& e) { return e.device_id == wid; });
    if (out_it != outputs_.end()) {
        auto dying = out_it->device;
        outputs_.erase(out_it);
        publish_outputs_locked();
        if (dying) {
            dying->stop();
        }
    }

    return WAVESYNC_OK;
}

WaveSyncResult Engine::set_volume(const char* device_id, float volume) {
    if (!device_id) return WAVESYNC_ERROR_INVALID_ARG;
    if (!std::isfinite(volume)) return WAVESYNC_ERROR_INVALID_ARG;

    volume = std::clamp(volume, 0.0f, 1.0f);

    std::lock_guard<std::mutex> lock(mutex_);

    std::wstring wid = utf8_to_wide(device_id);
    bool found = false;

    for (auto& sel : selected_devices_) {
        if (sel.id == wid) {
            sel.volume = volume;
            found = true;
            break;
        }
    }

    OutputDevice* output = find_output(wid);
    if (output) {
        output->set_volume(volume);
        found = true;
    }

    return found ? WAVESYNC_OK : WAVESYNC_ERROR_NOT_FOUND;
}

WaveSyncResult Engine::set_delay(const char* device_id, uint32_t delay_ms) {
    if (!device_id) return WAVESYNC_ERROR_INVALID_ARG;

    delay_ms = std::min(delay_ms, 500u);

    std::lock_guard<std::mutex> lock(mutex_);

    std::wstring wid = utf8_to_wide(device_id);
    bool found = false;

    for (auto& sel : selected_devices_) {
        if (sel.id == wid) {
            sel.delay_ms = delay_ms;
            found = true;
            break;
        }
    }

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

    OutputDevice* output = find_output(wid);
    if (output) {
        *out_delay_ms = output->get_delay_ms();
        return WAVESYNC_OK;
    }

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

    uint64_t total_underruns = 0;
    uint64_t total_overruns = 0;
    for (const auto& entry : outputs_) {
        total_underruns += entry.device->underruns();
        total_overruns += entry.device->overruns();
    }
    status->buffer_underruns = total_underruns;
    status->buffer_overruns = total_overruns;

    return WAVESYNC_OK;
}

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
    WaveSyncDeviceEventCallback cb = nullptr;
    std::string utf8_id;
    int32_t event_code = static_cast<int32_t>(type);

    {
        std::lock_guard<std::mutex> lock(mutex_);

        if (type == DeviceEventType::Removed || type == DeviceEventType::StateChanged) {
            bool is_active = device_manager_.is_device_available(device_id);
            if (!is_active) {
                auto it = std::find_if(outputs_.begin(), outputs_.end(),
                    [&device_id](const OutputEntry& e) { return e.device_id == device_id; });
                if (it != outputs_.end()) {
                    auto dying = it->device;
                    outputs_.erase(it);
                    publish_outputs_locked();
                    if (dying) {
                        dying->stop();
                    }
                }
            } else if (running_.load(std::memory_order_acquire) && capture_) {
                auto sel_it = std::find_if(selected_devices_.begin(), selected_devices_.end(),
                    [&device_id](const SelectedDevice& s) { return s.id == device_id; });

                if (sel_it != selected_devices_.end()) {
                    activate_output_locked(*sel_it, capture_->channels(), capture_->sample_rate());
                }
            }
        }

        if (type == DeviceEventType::DefaultChanged) {
            if (running_.load(std::memory_order_acquire)) {
                std::wstring new_default = device_manager_.get_default_device_id();

                if (capture_) {
                    capture_->stop();
                    capture_.reset();
                }

                capture_ = std::make_unique<LoopbackCapture>();
                HRESULT hr = capture_->initialize([this](const float* data, uint32_t frames) {
                    fanout_audio(data, frames);
                });

                if (FAILED(hr) || FAILED(capture_->start())) {
                    capture_.reset();
                    auto dying = outputs_;
                    outputs_.clear();
                    publish_outputs_locked();
                    for (auto& entry : dying) {
                        if (entry.device) entry.device->stop();
                    }
                    running_.store(false, std::memory_order_release);
                } else {
                    // Remove new default from outputs to avoid feedback
                    auto it = std::find_if(outputs_.begin(), outputs_.end(),
                        [&new_default](const OutputEntry& e) { return e.device_id == new_default; });
                    if (it != outputs_.end()) {
                        auto dying = it->device;
                        outputs_.erase(it);
                        publish_outputs_locked();
                        if (dying) dying->stop();
                    }
                }
            }
        }

        cb = external_event_callback_;
        utf8_id = wide_to_utf8(device_id);
    }

    // Never call into managed code while holding mutex_ (deadlock with UI).
    if (cb) {
        cb(utf8_id.c_str(), event_code);
    }
}

} // namespace wavesync
