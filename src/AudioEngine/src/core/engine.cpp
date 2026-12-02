/**
 * Engine — Core orchestrator implementation.
 */

#include "engine.h"
#include "routing_policy.h"
#include <cstring>
#include <algorithm>
#include <cmath>

namespace wavesync {

Engine::Engine() {
    worker_ = std::thread(&Engine::worker_loop, this);
}

Engine::~Engine() {
    worker_stop_.store(true, std::memory_order_release);
    work_cv_.notify_all();
    if (worker_.joinable()) {
        worker_.join();
    }
    stop();
    device_manager_.shutdown();
}

void Engine::worker_loop() {
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);

    while (!worker_stop_.load(std::memory_order_acquire)) {
        std::function<void()> job;
        {
            std::unique_lock<std::mutex> lock(work_mutex_);
            work_cv_.wait(lock, [this] {
                return worker_stop_.load(std::memory_order_acquire) || !work_queue_.empty();
            });
            if (worker_stop_.load(std::memory_order_acquire) && work_queue_.empty()) {
                break;
            }
            job = std::move(work_queue_.front());
            work_queue_.pop_front();
        }
        if (job) {
            job();
        }
    }

    CoUninitialize();
}

void Engine::enqueue_routing_refresh(bool restart_capture) {
    if (restart_capture) {
        capture_restart_pending_.store(true, std::memory_order_release);
    }
    routing_refresh_pending_.store(true, std::memory_order_release);

    {
        std::lock_guard<std::mutex> lock(work_mutex_);
            // Coalesce bursts (eMultimedia + eConsole DefaultChanged, plus StateChanged).
            work_queue_.clear();
            work_queue_.push_back([this] {
            // Brief settle time so Windows finishes flipping the default endpoint
            // (BT connect often raises StateChanged before DefaultChanged).
            Sleep(300);

            const bool restart = capture_restart_pending_.exchange(false, std::memory_order_acq_rel);
            routing_refresh_pending_.store(false, std::memory_order_release);

            std::lock_guard<std::mutex> engine_lock(mutex_);
            if (!running_.load(std::memory_order_acquire)) {
                return;
            }

            device_manager_.refresh_devices();
            std::wstring current_default = device_manager_.get_default_device_id();
            if (!managed_source_id_.empty() &&
                !routing::source_allowed(managed_source_id_, current_default, device_manager_.is_device_available(current_default))) {
                stop_locked();
                return;
            }
            const bool default_changed = (current_default != capture_default_id_);

            if (restart || default_changed) {
                restart_capture_and_resync_locked();
            } else {
                resync_outputs_for_routing_locked();
            }
        });
    }
    work_cv_.notify_one();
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
    if (!routing::output_allowed(sel.id, capture_default_id_, default_id)) {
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
    hr = output->initialize(mm_device, sel.id, channels, rate, drift_enabled_);
    mm_device->Release();
    if (FAILED(hr)) {
        return (hr == AUDCLNT_E_UNSUPPORTED_FORMAT) ? WAVESYNC_ERROR_FORMAT : WAVESYNC_ERROR_AUDIO_CLIENT;
    }

    output->set_volume(sel.volume);
    output->set_delay_ms(sel.delay_ms);
    output->set_filter(sel.cutoff_hz, sel.protect);
    output->set_eq(sel.eq);
    output->set_dynamics(sel.dynamics_mode);
    output->set_leveling(sel.leveling);
    output->set_dialogue(sel.dialogue);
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

void Engine::resync_outputs_for_routing_locked() {
    // Capture mix format may have changed with the new default endpoint, so rebuild
    // every WaveSync render pipeline against the current capture format.
    auto dying = std::move(outputs_);
    outputs_.clear();
    publish_outputs_locked();
    for (auto& entry : dying) {
        if (entry.device) {
            entry.device->stop();
        }
    }

    if (!capture_ || !running_.load(std::memory_order_acquire)) {
        return;
    }

    uint32_t channels = capture_->channels();
    uint32_t rate = capture_->sample_rate();
    for (const auto& sel : selected_devices_) {
        activate_output_locked(sel, channels, rate);
    }
}

void Engine::restart_capture_and_resync_locked() {
    if (capture_) {
        capture_->stop();
        capture_.reset();
    }

    // Drop existing outputs before capture format may change.
    auto dying = std::move(outputs_);
    outputs_.clear();
    publish_outputs_locked();
    for (auto& entry : dying) {
        if (entry.device) {
            entry.device->stop();
        }
    }

    const auto source_id = device_manager_.get_default_device_id();
    if (!routing::source_allowed(managed_source_id_, source_id, device_manager_.is_device_available(source_id))) {
        stop_locked();
        return;
    }
    capture_ = std::make_unique<LoopbackCapture>();
    HRESULT hr = capture_->initialize([this](const float* data, uint32_t frames) {
        fanout_audio(data, frames);
    }, source_id);

    if (FAILED(hr) || FAILED(capture_->start())) {
        capture_.reset();
        capture_default_id_.clear();
        running_.store(false, std::memory_order_release);
        return;
    }

    capture_default_id_ = source_id;
    resync_outputs_for_routing_locked();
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

WaveSyncResult Engine::set_managed_source(const char* id) {
    if (!id) return WAVESYNC_ERROR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(mutex_);
    if (running_.load(std::memory_order_acquire)) return WAVESYNC_ERROR_ALREADY_RUNNING;
    managed_source_id_ = utf8_to_wide(id);
    return WAVESYNC_OK;
}

WaveSyncResult Engine::start() {
    std::lock_guard<std::mutex> lock(mutex_);

    if (!initialized_) return WAVESYNC_ERROR_COM;
    if (running_.load(std::memory_order_acquire)) return WAVESYNC_ERROR_ALREADY_RUNNING;

    if (selected_devices_.empty()) {
        return WAVESYNC_ERROR_INVALID_ARG;
    }

    if (FAILED(device_manager_.refresh_devices())) return WAVESYNC_ERROR_COM;
    const auto default_id = device_manager_.get_default_device_id();
    if (!routing::source_allowed(managed_source_id_, default_id, device_manager_.is_device_available(default_id)))
        return WAVESYNC_ERROR_DISCONNECTED;
    capture_ = std::make_unique<LoopbackCapture>();
    HRESULT hr = capture_->initialize([this](const float* data, uint32_t frames) {
        fanout_audio(data, frames);
    }, default_id);
    if (FAILED(hr)) {
        capture_.reset();
        return (hr == AUDCLNT_E_UNSUPPORTED_FORMAT) ? WAVESYNC_ERROR_FORMAT : WAVESYNC_ERROR_AUDIO_CLIENT;
    }

    uint32_t cap_channels = capture_->channels();
    uint32_t cap_rate = capture_->sample_rate();
    capture_default_id_ = default_id;

    outputs_.clear();
    publish_outputs_locked();

    for (const auto& sel : selected_devices_) {
        if (!routing::output_allowed(sel.id, capture_default_id_, device_manager_.get_default_device_id())) {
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
    output->set_filter(sel.cutoff_hz, sel.protect);
    output->set_eq(sel.eq);
    output->set_dynamics(sel.dynamics_mode);
    output->set_leveling(sel.leveling);
            OutputEntry entry;
            entry.device_id = sel.id;
            entry.device = std::move(output);
            outputs_.push_back(std::move(entry));
        }
    }

    if (!managed_source_id_.empty() &&
        (outputs_.empty() || !routing::source_allowed(managed_source_id_, device_manager_.get_default_device_id(), device_manager_.is_device_available(managed_source_id_)))) {
        stop_locked();
        return WAVESYNC_ERROR_DISCONNECTED;
    }
    publish_outputs_locked();

    hr = capture_->start();
    if (FAILED(hr)) {
        outputs_.clear();
        publish_outputs_locked();
        capture_.reset();
        return WAVESYNC_ERROR_AUDIO_CLIENT;
    }

    // Report start success only if at least one output actually starts.
    outputs_.erase(std::remove_if(outputs_.begin(), outputs_.end(), [](auto& entry) {
        return FAILED(entry.device->start());
    }), outputs_.end());
    publish_outputs_locked();
    if (outputs_.empty()) {
        stop_locked();
        return WAVESYNC_ERROR_AUDIO_CLIENT;
    }

    capture_default_id_ = default_id;
    running_.store(true, std::memory_order_release);
    return WAVESYNC_OK;
}

WaveSyncResult Engine::stop() {
    std::lock_guard<std::mutex> lock(mutex_);

    stop_locked();
    return WAVESYNC_OK;
}

void Engine::stop_locked() {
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
    capture_default_id_.clear();
    running_.store(false, std::memory_order_release);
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

WaveSyncResult Engine::set_dialogue(const char* device_id,bool enabled) {
    if(!device_id)return WAVESYNC_ERROR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(mutex_);
    const auto wid=utf8_to_wide(device_id);
    for(auto& sel:selected_devices_){
        if(sel.id!=wid)continue;
        sel.dialogue=enabled;
        if(auto* output=find_output(wid))output->set_dialogue(enabled);
        return WAVESYNC_OK;
    }
    return WAVESYNC_ERROR_NOT_FOUND;
}

WaveSyncResult Engine::set_leveling(const char* device_id, bool enabled) {
    if (!device_id) return WAVESYNC_ERROR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(mutex_);
    const auto wid = utf8_to_wide(device_id);
    for (auto& sel : selected_devices_) {
        if (sel.id != wid) continue;
        sel.leveling = enabled;
        if (auto* output = find_output(wid)) output->set_leveling(enabled);
        return WAVESYNC_OK;
    }
    return WAVESYNC_ERROR_NOT_FOUND;
}

WaveSyncResult Engine::set_dynamics(const char* device_id, uint32_t mode) {
    if (!device_id || mode > 2) return WAVESYNC_ERROR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(mutex_);
    const auto wid = utf8_to_wide(device_id);
    for (auto& sel : selected_devices_) {
        if (sel.id != wid) continue;
        sel.dynamics_mode = mode;
        if (auto* output = find_output(wid)) output->set_dynamics(mode);
        return WAVESYNC_OK;
    }
    return WAVESYNC_ERROR_NOT_FOUND;
}

WaveSyncResult Engine::set_eq(const char* device_id, dsp::ToneSettings settings) {
    if (!device_id || !settings.valid()) return WAVESYNC_ERROR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(mutex_);
    const auto wid = utf8_to_wide(device_id);
    for (auto& sel : selected_devices_) {
        if (sel.id != wid) continue;
        sel.eq = settings;
        if (auto* output = find_output(wid)) output->set_eq(settings);
        return WAVESYNC_OK;
    }
    return WAVESYNC_ERROR_NOT_FOUND;
}

WaveSyncResult Engine::set_filter(const char* device_id, uint32_t cutoff_hz, bool protect) {
    if (!device_id || cutoff_hz > 500) return WAVESYNC_ERROR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(mutex_);
    const auto wid = utf8_to_wide(device_id);
    for (auto& sel : selected_devices_) {
        if (sel.id != wid) continue;
        sel.cutoff_hz = cutoff_hz;
        sel.protect = protect;
        if (auto* output = find_output(wid)) output->set_filter(cutoff_hz, protect);
        return WAVESYNC_OK;
    }
    return WAVESYNC_ERROR_NOT_FOUND;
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

WaveSyncResult Engine::configure_drift(bool enabled) {
    std::lock_guard<std::mutex> lock(mutex_);
    if(running_.load(std::memory_order_acquire))return WAVESYNC_ERROR_ALREADY_RUNNING;
    drift_enabled_=enabled;
    return WAVESYNC_OK;
}

WaveSyncResult Engine::set_output_rate_ppm(const char* id,uint64_t generation,uint32_t delay,uint64_t underruns,uint64_t overruns,int32_t ppm) {
    if(!id||!*id||ppm < -250||ppm > 250)return WAVESYNC_ERROR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(mutex_);
    if(!running_.load(std::memory_order_acquire)||!drift_enabled_)return WAVESYNC_ERROR_NOT_RUNNING;
    auto* output=find_output(utf8_to_wide(id));
    if(!output||!output->is_running()||output->generation()!=generation)return WAVESYNC_ERROR_NOT_FOUND;
    if(ppm!=0&&(output->get_delay_ms()!=delay||output->underruns()!=underruns||output->overruns()!=overruns))
        return WAVESYNC_ERROR_BUFFER;
    return SUCCEEDED(output->set_rate_ppm(ppm))?WAVESYNC_OK:WAVESYNC_ERROR_AUDIO_CLIENT;
}

WaveSyncResult Engine::get_output_health(const char* id,WaveSyncOutputHealth* health) {
    if (!id || !*id || !health) return WAVESYNC_ERROR_INVALID_ARG;
    *health = {};
    std::lock_guard<std::mutex> lock(mutex_);
    if (!running_.load(std::memory_order_acquire)) return WAVESYNC_ERROR_NOT_RUNNING;
    auto* output = find_output(utf8_to_wide(id));
    if (!output || !output->is_running()) return WAVESYNC_ERROR_NOT_FOUND;
    health->sample_rate = output->sample_rate();
    health->queued_frames = output->queued_frames();
    health->capacity_frames = output->capacity_frames();
    health->delay_ms = output->get_delay_ms();
    health->generation = output->generation();
    health->underruns = output->underruns();
    health->overruns = output->overruns();
    return WAVESYNC_OK;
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
    bool schedule_routing = false;
    bool restart_capture = false;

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
            } else if (running_.load(std::memory_order_acquire)) {
                // Reconnect — default may flip to this device; rebuild off the COM thread.
                schedule_routing = true;
                restart_capture = true; // safe: worker compares capture_default_id_
            }
        }

        if (type == DeviceEventType::Added && running_.load(std::memory_order_acquire)) {
            schedule_routing = true;
            restart_capture = true;
        }

        if (type == DeviceEventType::DefaultChanged &&
            running_.load(std::memory_order_acquire)) {
            schedule_routing = true;
            restart_capture = true;
        }

        cb = external_event_callback_;
        utf8_id = wide_to_utf8(device_id);
    }

    // Never call into managed code while holding mutex_.
    if (cb) {
        cb(utf8_id.c_str(), event_code);
    }

    if (schedule_routing) {
        enqueue_routing_refresh(restart_capture);
    }
}

} // namespace wavesync
