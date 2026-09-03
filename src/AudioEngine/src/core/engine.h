#pragma once
/**
 * Engine — Core audio engine orchestrator.
 * 
 * Coordinates all audio components:
 *   - DeviceManager (enumeration)
 *   - LoopbackCapture (system audio capture)
 *   - RingBuffer (shared audio buffer)
 *   - OutputDevice[] (per-device WASAPI renderers)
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

namespace wavesync {

/**
 * Main engine class — orchestrates the entire audio pipeline.
 * 
 * Lifecycle:
 *   1. Create → engine_create()
 *   2. Get devices → wavesync_get_devices()
 *   3. Add outputs → wavesync_add_output()
 *   4. Start → wavesync_engine_start()
 *   5. ... audio flows ...
 *   6. Stop → wavesync_engine_stop()
 *   7. Destroy → wavesync_engine_destroy()
 */
class Engine {
public:
    Engine();
    ~Engine();

    // Non-copyable
    Engine(const Engine&) = delete;
    Engine& operator=(const Engine&) = delete;

    /**
     * Initialize the engine (COM, device enumeration).
     */
    WaveSyncResult initialize();

    /**
     * Start audio capture and playback.
     */
    WaveSyncResult start();

    /**
     * Stop audio capture and playback.
     */
    WaveSyncResult stop();

    /**
     * Get available output devices.
     */
    WaveSyncResult get_devices(WaveSyncDeviceInfo* devices, int32_t capacity, int32_t* out_count);

    /**
     * Refresh the device list.
     */
    WaveSyncResult refresh_devices();

    /**
     * Add an output device by ID.
     */
    WaveSyncResult add_output(const char* device_id);

    /**
     * Remove an output device by ID.
     */
    WaveSyncResult remove_output(const char* device_id);

    /**
     * Set per-device volume.
     */
    WaveSyncResult set_volume(const char* device_id, float volume);

    /**
     * Set per-device delay in milliseconds (0 to 500 ms).
     */
    WaveSyncResult set_delay(const char* device_id, uint32_t delay_ms);

    /**
     * Get per-device delay in milliseconds.
     */
    WaveSyncResult get_delay(const char* device_id, uint32_t* out_delay_ms);

    /**
     * Get engine status.
     */
    WaveSyncResult get_status(WaveSyncEngineStatus* status);

    /**
     * Set the C ABI device event callback for real-time notifications.
     */
    void set_device_event_callback(WaveSyncDeviceEventCallback callback) {
        external_event_callback_ = callback;
    }

    bool is_running() const { return running_.load(std::memory_order_acquire); }

private:
    void on_device_event(DeviceEventType type, const std::wstring& device_id);

    WaveSyncDeviceEventCallback external_event_callback_ = nullptr;
    /**
     * Convert a UTF-8 string to wide string.
     */
    static std::wstring utf8_to_wide(const char* str);

    /**
     * Convert a wide string to UTF-8.
     */
    static std::string wide_to_utf8(const std::wstring& wstr);

    /**
     * Find an output device by its wide string ID.
     */
    OutputDevice* find_output(const std::wstring& device_id);

    DeviceManager device_manager_;
    std::unique_ptr<LoopbackCapture> capture_;

    struct OutputEntry {
        std::wstring device_id;
        std::unique_ptr<OutputDevice> device;
    };
    std::vector<OutputEntry> outputs_;

    struct SelectedDevice {
        std::wstring id;
        float volume = 1.0f;
        uint32_t delay_ms = 0;
    };
    std::vector<SelectedDevice> selected_devices_;

    std::mutex mutex_;
    std::atomic<bool> running_{false};
    bool initialized_ = false;

    // Ring buffer config
    static constexpr uint32_t RING_BUFFER_FRAMES = 48000; // ~1 second at 48kHz
    static constexpr uint32_t DEFAULT_CHANNELS = 2;
};

} // namespace wavesync

#endif // WAVESYNC_CORE_ENGINE_H
