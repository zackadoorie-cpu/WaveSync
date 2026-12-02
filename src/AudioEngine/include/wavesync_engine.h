/**
 * WaveSync Audio Engine — Public C API
 * 
 * This header defines the stable C ABI interface between the C++ audio engine
 * and the C# WinUI 3 application. All types are C-compatible.
 * 
 * Rules:
 *   - No C++ types (std::string, std::vector, etc.) across this boundary
 *   - No C++ exceptions across this boundary
 *   - All functions return WaveSyncResult error codes
 *   - Strings are null-terminated UTF-8 char*
 */

#ifndef WAVESYNC_ENGINE_H
#define WAVESYNC_ENGINE_H

#ifdef __cplusplus
extern "C" {
#endif

#ifdef WAVESYNC_EXPORTS
    #define WAVESYNC_API __declspec(dllexport)
#else
    #define WAVESYNC_API __declspec(dllimport)
#endif

#include <stdint.h>
#include <stddef.h>

/* ============================================================
 * Error Codes
 * ============================================================ */

typedef enum WaveSyncResult {
    WAVESYNC_OK                  = 0,
    WAVESYNC_ERROR_INVALID_ARG   = 1,
    WAVESYNC_ERROR_NOT_FOUND     = 2,
    WAVESYNC_ERROR_DISCONNECTED  = 3,
    WAVESYNC_ERROR_FORMAT        = 4,
    WAVESYNC_ERROR_AUDIO_CLIENT  = 5,
    WAVESYNC_ERROR_BUFFER        = 6,
    WAVESYNC_ERROR_ALREADY_RUNNING = 7,
    WAVESYNC_ERROR_NOT_RUNNING   = 8,
    WAVESYNC_ERROR_COM           = 9,
    WAVESYNC_ERROR_UNKNOWN       = 99
} WaveSyncResult;

/* ============================================================
 * Data Structures
 * ============================================================ */

/**
 * Audio device information.
 * All strings are null-terminated UTF-8.
 */
typedef struct WaveSyncDeviceInfo {
    char id[256];           /* Windows endpoint device ID */
    char name[256];         /* Friendly display name */
    int32_t is_default;     /* 1 if default device, 0 otherwise */
    int32_t is_active;      /* 1 if device state is active */
    int32_t supports_render; /* 1 if device supports audio output */
} WaveSyncDeviceInfo;

/**
 * Engine status information.
 */
typedef struct WaveSyncEngineStatus {
    int32_t is_running;
    int32_t capture_sample_rate;
    int32_t capture_channels;
    int32_t output_count;
    uint64_t frames_captured;
    uint64_t buffer_underruns;
    uint64_t buffer_overruns;
} WaveSyncEngineStatus;

/**
 * Opaque engine handle.
 */
typedef void* WaveSyncEngine;

/* ============================================================
 * Lifecycle
 * ============================================================ */

/**
 * Create a new audio engine instance.
 * @param out_engine  Receives the engine handle on success.
 * @return WAVESYNC_OK on success.
 */
WAVESYNC_API WaveSyncResult wavesync_engine_create(WaveSyncEngine* out_engine);

/**
 * Destroy an engine instance and release all resources.
 * Stops playback if running.
 * @param engine  Engine handle (may be NULL).
 */
WAVESYNC_API void wavesync_engine_destroy(WaveSyncEngine engine);

/**
 * Start audio capture and playback on all added output devices.
 */
WAVESYNC_API WaveSyncResult wavesync_engine_start(WaveSyncEngine engine);
/* Empty id restores ordinary default-following mode. Call only while stopped. */
WAVESYNC_API WaveSyncResult wavesync_set_managed_source(WaveSyncEngine engine, const char* id);

/**
 * Stop audio capture and playback.
 */
WAVESYNC_API WaveSyncResult wavesync_engine_stop(WaveSyncEngine engine);

/* ============================================================
 * Device Management
 * ============================================================ */

/**
 * Get available audio output devices.
 * @param engine    Engine handle.
 * @param devices   Caller-allocated array to receive device info.
 * @param capacity  Size of the devices array.
 * @param out_count Receives the number of devices written.
 * @return WAVESYNC_OK on success.
 */
WAVESYNC_API WaveSyncResult wavesync_get_devices(
    WaveSyncEngine engine,
    WaveSyncDeviceInfo* devices,
    int32_t capacity,
    int32_t* out_count
);

/**
 * Refresh the device list (re-enumerate).
 */
WAVESYNC_API WaveSyncResult wavesync_refresh_devices(WaveSyncEngine engine);

/**
 * Add an output device by its ID.
 */
WAVESYNC_API WaveSyncResult wavesync_add_output(
    WaveSyncEngine engine,
    const char* device_id
);

/**
 * Remove an output device by its ID.
 */
WAVESYNC_API WaveSyncResult wavesync_remove_output(
    WaveSyncEngine engine,
    const char* device_id
);

/* ============================================================
 * Per-Device Controls
 * ============================================================ */

/**
 * Set volume for a specific output device.
 * @param volume  0.0 (mute) to 1.0 (full volume).
 */
WAVESYNC_API WaveSyncResult wavesync_set_volume(
    WaveSyncEngine engine,
    const char* device_id,
    float volume
);

/**
 * Set synchronization delay for a specific output device (0 to 500 ms).
 * @param delay_ms  Delay in milliseconds (0 = no extra delay).
 */
WAVESYNC_API WaveSyncResult wavesync_set_device_dialogue(WaveSyncEngine engine,const char* device_id,int32_t enabled);

WAVESYNC_API WaveSyncResult wavesync_set_device_leveling(WaveSyncEngine engine, const char* device_id, int32_t enabled);

WAVESYNC_API WaveSyncResult wavesync_set_device_dynamics(WaveSyncEngine engine, const char* device_id, uint32_t mode);

WAVESYNC_API WaveSyncResult wavesync_set_device_eq(WaveSyncEngine engine, const char* device_id, int32_t bass, int32_t mid, int32_t treble, int32_t enabled);

WAVESYNC_API WaveSyncResult wavesync_set_device_filter(WaveSyncEngine engine, const char* device_id, uint32_t cutoff_hz, int32_t protect);

WAVESYNC_API WaveSyncResult wavesync_set_device_delay(
    WaveSyncEngine engine,
    const char* device_id,
    uint32_t delay_ms
);

/**
 * Get current synchronization delay for a specific output device.
 */
WAVESYNC_API WaveSyncResult wavesync_get_device_delay(
    WaveSyncEngine engine,
    const char* device_id,
    uint32_t* out_delay_ms
);

/* Calibration microphone readiness; no audio samples leave the native check. */
typedef struct WaveSyncMicInfo { uint16_t id[512]; uint16_t name[512]; } WaveSyncMicInfo;
typedef struct WaveSyncMicReport {
    uint32_t sample_rate, channels;
    uint64_t frames;
    double rms, peak;
    uint64_t clipped;
    uint32_t invalid, timestamp_errors, discontinuities;
} WaveSyncMicReport;
WAVESYNC_API WaveSyncResult wavesync_list_microphones(WaveSyncMicInfo* items, int32_t capacity, int32_t* count);
WAVESYNC_API WaveSyncResult wavesync_check_microphone(const wchar_t* id, WaveSyncMicReport* report);
/* Explicit isolated low-level speaker probe; call with normal playback stopped. */
WAVESYNC_API WaveSyncResult wavesync_test_speaker(const wchar_t* id);
/* Diagnostic only: relative to nominal software render start, not full engine latency. */
typedef struct WaveSyncAcousticReport {
    uint32_t accepted, lag_samples;
    double score, competing_score, start_bracket_ms;
} WaveSyncAcousticReport;
WAVESYNC_API WaveSyncResult wavesync_measure_speaker(const wchar_t* speaker,const wchar_t* microphone,WaveSyncAcousticReport* report);
/* Managed baseline: pinned virtual source, normal capture/render components, no extra delay or DSP. */
WAVESYNC_API WaveSyncResult wavesync_measure_managed_path(const wchar_t* source,const wchar_t* speaker,const wchar_t* microphone,WaveSyncAcousticReport* report);

/* ============================================================
 * Status & Diagnostics
 * ============================================================ */

/* Approximate software queue snapshot for an active managed output.
 * Not hardware presentation latency or a measured clock rate. */
typedef struct WaveSyncOutputHealth {
    uint32_t sample_rate, queued_frames, capacity_frames, delay_ms;
    uint64_t generation, underruns, overruns;
} WaveSyncOutputHealth;
WAVESYNC_API WaveSyncResult wavesync_get_output_health(WaveSyncEngine engine,const char* device_id,WaveSyncOutputHealth* out_health);
/* Experimental session-only rate adjustment; configure while stopped.
 * Apply only on a non-real-time control thread. PPM range +/-250. */
WAVESYNC_API WaveSyncResult wavesync_configure_drift(WaveSyncEngine engine,int32_t enabled);
WAVESYNC_API WaveSyncResult wavesync_set_output_rate_ppm(WaveSyncEngine engine,const char* id,uint64_t generation,uint32_t delay_ms,uint64_t underruns,uint64_t overruns,int32_t ppm);

/**
 * Get current engine status.
 */
WAVESYNC_API WaveSyncResult wavesync_get_status(
    WaveSyncEngine engine,
    WaveSyncEngineStatus* out_status
);
/**
 * Device event callback type for hotplug/removal notifications.
 * @param device_id   UTF-8 device identifier.
 * @param event_type  0 = Added, 1 = Removed, 2 = StateChanged, 3 = DefaultChanged.
 */
typedef void (*WaveSyncDeviceEventCallback)(const char* device_id, int32_t event_type);

/**
 * Register a callback for real-time device hotplug / disconnect / reconnect events.
 */
WAVESYNC_API WaveSyncResult wavesync_set_device_event_callback(
    WaveSyncEngine engine,
    WaveSyncDeviceEventCallback callback
);

#ifdef __cplusplus
}
#endif

#endif /* WAVESYNC_ENGINE_H */
