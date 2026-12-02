#pragma once
/**
 * Engine — Core audio engine orchestrator.
 */

#ifndef WAVESYNC_CORE_ENGINE_H
#define WAVESYNC_CORE_ENGINE_H

#include "../devices/device_manager.h"
#include "../capture/loopback_capture.h"
#include "../output/output_device.h"
#include "../buffer/ring_buffer.h"
#include "../../include/wavesync_engine.h"

#include <memory>
#include <vector>
#include <string>
#include <mutex>
#include <atomic>
#include <thread>
#include <condition_variable>
#include <deque>
#include <functional>

namespace wavesync {

class Engine {
public:
    Engine();
    ~Engine();

    Engine(const Engine&) = delete;
    Engine& operator=(const Engine&) = delete;

    WaveSyncResult initialize();
    WaveSyncResult start();
    WaveSyncResult set_managed_source(const char* id);
    WaveSyncResult stop();

    WaveSyncResult get_devices(WaveSyncDeviceInfo* devices, int32_t capacity, int32_t* out_count);
    WaveSyncResult refresh_devices();
    WaveSyncResult add_output(const char* device_id);
    WaveSyncResult remove_output(const char* device_id);

    WaveSyncResult set_volume(const char* device_id, float volume);
    WaveSyncResult set_dialogue(const char* device_id,bool enabled);
    WaveSyncResult set_leveling(const char* device_id, bool enabled);
    WaveSyncResult set_dynamics(const char* device_id, uint32_t mode);
    WaveSyncResult set_eq(const char* device_id, dsp::ToneSettings settings);
    WaveSyncResult set_filter(const char* device_id, uint32_t cutoff_hz, bool protect);
    WaveSyncResult set_delay(const char* device_id, uint32_t delay_ms);
    WaveSyncResult get_delay(const char* device_id, uint32_t* out_delay_ms);
    WaveSyncResult get_status(WaveSyncEngineStatus* status);
    WaveSyncResult get_output_health(const char* id,WaveSyncOutputHealth* health);
    WaveSyncResult configure_drift(bool enabled);
    WaveSyncResult set_output_rate_ppm(const char* id,uint64_t generation,uint32_t delay,uint64_t underruns,uint64_t overruns,int32_t ppm);

    void set_device_event_callback(WaveSyncDeviceEventCallback callback) {
        std::lock_guard<std::mutex> lock(mutex_);
        external_event_callback_ = callback;
    }

    bool is_running() const { return running_.load(std::memory_order_acquire); }

private:
    using OutputDeviceList = std::vector<std::shared_ptr<OutputDevice>>;

    struct OutputEntry {
        std::wstring device_id;
        std::shared_ptr<OutputDevice> device;
    };

    struct SelectedDevice {
        std::wstring id;
        float volume = 1.0f;
        uint32_t delay_ms = 0;
        uint32_t cutoff_hz = 0;
        bool protect = false;
        dsp::ToneSettings eq{};
        uint32_t dynamics_mode = 0;
        bool leveling = false;
        bool dialogue = false;
    };

    void on_device_event(DeviceEventType type, const std::wstring& device_id);
    void publish_outputs_locked();
    void stop_locked();
    void fanout_audio(const float* data, uint32_t frames);
    WaveSyncResult activate_output_locked(const SelectedDevice& sel, uint32_t channels, uint32_t rate);
    void resync_outputs_for_routing_locked();
    void restart_capture_and_resync_locked();
    void enqueue_routing_refresh(bool restart_capture);
    void worker_loop();
    OutputDevice* find_output(const std::wstring& device_id);

    static std::wstring utf8_to_wide(const char* str);
    static std::string wide_to_utf8(const std::wstring& wstr);

    DeviceManager device_manager_;
    std::unique_ptr<LoopbackCapture> capture_;
    std::wstring capture_default_id_;
    std::wstring managed_source_id_;

    std::vector<OutputEntry> outputs_;
    std::atomic<std::shared_ptr<OutputDeviceList>> published_outputs_;

    std::vector<SelectedDevice> selected_devices_;

    std::mutex mutex_;
    std::atomic<bool> running_{false};
    bool initialized_ = false;
    bool drift_enabled_ = false;

    // Deferred work — never do WASAPI Activate/Start on the IMMNotificationClient thread.
    std::mutex work_mutex_;
    std::condition_variable work_cv_;
    std::deque<std::function<void()>> work_queue_;
    std::thread worker_;
    std::atomic<bool> worker_stop_{false};
    std::atomic<bool> routing_refresh_pending_{false};
    std::atomic<bool> capture_restart_pending_{false};

    WaveSyncDeviceEventCallback external_event_callback_ = nullptr;
};

} // namespace wavesync

#endif // WAVESYNC_CORE_ENGINE_H
