/**
 * WaveSync Audio Engine — C ABI Implementation
 * 
 * This file implements the public C API defined in wavesync_engine.h.
 * It wraps the C++ Engine class behind a flat C interface.
 * 
 * Rules:
 *   - No C++ exceptions escape these functions
 *   - All errors returned as WaveSyncResult codes
 *   - Engine handle is an opaque void* to Engine*
 */

#include "../include/wavesync_engine.h"
#include "core/engine.h"

#include <new> // for nothrow

using namespace wavesync;

/* ============================================================
 * Lifecycle
 * ============================================================ */

WAVESYNC_API WaveSyncResult wavesync_engine_create(WaveSyncEngine* out_engine) {
    if (!out_engine) return WAVESYNC_ERROR_INVALID_ARG;

    try {
        auto* engine = new (std::nothrow) Engine();
        if (!engine) return WAVESYNC_ERROR_UNKNOWN;

        WaveSyncResult result = engine->initialize();
        if (result != WAVESYNC_OK) {
            delete engine;
            return result;
        }

        *out_engine = static_cast<WaveSyncEngine>(engine);
        return WAVESYNC_OK;
    } catch (...) {
        return WAVESYNC_ERROR_UNKNOWN;
    }
}

WAVESYNC_API void wavesync_engine_destroy(WaveSyncEngine engine) {
    if (!engine) return;

    try {
        auto* eng = static_cast<Engine*>(engine);
        delete eng;
    } catch (...) {
        // Swallow — destructor should not throw
    }
}

WAVESYNC_API WaveSyncResult wavesync_set_managed_source(WaveSyncEngine engine, const char* id) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;
    try { return static_cast<Engine*>(engine)->set_managed_source(id); }
    catch (...) { return WAVESYNC_ERROR_UNKNOWN; }
}

WAVESYNC_API WaveSyncResult wavesync_engine_start(WaveSyncEngine engine) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;

    try {
        return static_cast<Engine*>(engine)->start();
    } catch (...) {
        return WAVESYNC_ERROR_UNKNOWN;
    }
}

WAVESYNC_API WaveSyncResult wavesync_engine_stop(WaveSyncEngine engine) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;

    try {
        return static_cast<Engine*>(engine)->stop();
    } catch (...) {
        return WAVESYNC_ERROR_UNKNOWN;
    }
}

/* ============================================================
 * Device Management
 * ============================================================ */

WAVESYNC_API WaveSyncResult wavesync_get_devices(
    WaveSyncEngine engine,
    WaveSyncDeviceInfo* devices,
    int32_t capacity,
    int32_t* out_count
) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;

    try {
        return static_cast<Engine*>(engine)->get_devices(devices, capacity, out_count);
    } catch (...) {
        return WAVESYNC_ERROR_UNKNOWN;
    }
}

WAVESYNC_API WaveSyncResult wavesync_refresh_devices(WaveSyncEngine engine) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;

    try {
        return static_cast<Engine*>(engine)->refresh_devices();
    } catch (...) {
        return WAVESYNC_ERROR_UNKNOWN;
    }
}

WAVESYNC_API WaveSyncResult wavesync_add_output(
    WaveSyncEngine engine,
    const char* device_id
) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;

    try {
        return static_cast<Engine*>(engine)->add_output(device_id);
    } catch (...) {
        return WAVESYNC_ERROR_UNKNOWN;
    }
}

WAVESYNC_API WaveSyncResult wavesync_remove_output(
    WaveSyncEngine engine,
    const char* device_id
) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;

    try {
        return static_cast<Engine*>(engine)->remove_output(device_id);
    } catch (...) {
        return WAVESYNC_ERROR_UNKNOWN;
    }
}

/* ============================================================
 * Per-Device Controls
 * ============================================================ */

WAVESYNC_API WaveSyncResult wavesync_set_volume(
    WaveSyncEngine engine,
    const char* device_id,
    float volume
) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;

    try {
        return static_cast<Engine*>(engine)->set_volume(device_id, volume);
    } catch (...) {
        return WAVESYNC_ERROR_UNKNOWN;
    }
}

WAVESYNC_API WaveSyncResult wavesync_set_device_dialogue(WaveSyncEngine engine,const char* device_id,int32_t enabled) {
    if(!engine||(enabled!=0&&enabled!=1))return WAVESYNC_ERROR_INVALID_ARG;
    try{return static_cast<Engine*>(engine)->set_dialogue(device_id,enabled!=0);}
    catch(...){return WAVESYNC_ERROR_UNKNOWN;}
}
WAVESYNC_API WaveSyncResult wavesync_set_device_leveling(WaveSyncEngine engine, const char* device_id, int32_t enabled) {
    if (!engine || (enabled != 0 && enabled != 1)) return WAVESYNC_ERROR_INVALID_ARG;
    try { return static_cast<Engine*>(engine)->set_leveling(device_id, enabled != 0); }
    catch (...) { return WAVESYNC_ERROR_UNKNOWN; }
}

WAVESYNC_API WaveSyncResult wavesync_set_device_dynamics(WaveSyncEngine engine, const char* device_id, uint32_t mode) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;
    try { return static_cast<Engine*>(engine)->set_dynamics(device_id, mode); }
    catch (...) { return WAVESYNC_ERROR_UNKNOWN; }
}

WAVESYNC_API WaveSyncResult wavesync_set_device_eq(WaveSyncEngine engine, const char* device_id, int32_t bass, int32_t mid, int32_t treble, int32_t enabled) {
    if (!engine || (enabled != 0 && enabled != 1)) return WAVESYNC_ERROR_INVALID_ARG;
    try { return static_cast<Engine*>(engine)->set_eq(device_id, {bass,mid,treble,enabled!=0}); }
    catch (...) { return WAVESYNC_ERROR_UNKNOWN; }
}

WAVESYNC_API WaveSyncResult wavesync_set_device_filter(WaveSyncEngine engine, const char* device_id, uint32_t cutoff_hz, int32_t protect) {
    if (!engine || (protect != 0 && protect != 1)) return WAVESYNC_ERROR_INVALID_ARG;
    try { return static_cast<Engine*>(engine)->set_filter(device_id, cutoff_hz, protect != 0); }
    catch (...) { return WAVESYNC_ERROR_UNKNOWN; }
}

WAVESYNC_API WaveSyncResult wavesync_set_device_delay(
    WaveSyncEngine engine,
    const char* device_id,
    uint32_t delay_ms
) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;

    try {
        return static_cast<Engine*>(engine)->set_delay(device_id, delay_ms);
    } catch (...) {
        return WAVESYNC_ERROR_UNKNOWN;
    }
}

WAVESYNC_API WaveSyncResult wavesync_get_device_delay(
    WaveSyncEngine engine,
    const char* device_id,
    uint32_t* out_delay_ms
) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;

    try {
        return static_cast<Engine*>(engine)->get_delay(device_id, out_delay_ms);
    } catch (...) {
        return WAVESYNC_ERROR_UNKNOWN;
    }
}

/* ============================================================
 * Status & Diagnostics
 * ============================================================ */

WAVESYNC_API WaveSyncResult wavesync_configure_drift(WaveSyncEngine engine,int32_t enabled) {
    if(!engine||(enabled!=0&&enabled!=1))return WAVESYNC_ERROR_INVALID_ARG;
    try{return static_cast<Engine*>(engine)->configure_drift(enabled!=0);}catch(...){return WAVESYNC_ERROR_UNKNOWN;}
}
WAVESYNC_API WaveSyncResult wavesync_set_output_rate_ppm(WaveSyncEngine engine,const char* id,uint64_t generation,uint32_t delay,uint64_t underruns,uint64_t overruns,int32_t ppm) {
    if(!engine)return WAVESYNC_ERROR_INVALID_ARG;
    try{return static_cast<Engine*>(engine)->set_output_rate_ppm(id,generation,delay,underruns,overruns,ppm);}catch(...){return WAVESYNC_ERROR_UNKNOWN;}
}

WAVESYNC_API WaveSyncResult wavesync_get_output_health(WaveSyncEngine engine,const char* id,WaveSyncOutputHealth* health) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;
    try { return static_cast<Engine*>(engine)->get_output_health(id,health); }
    catch (...) { return WAVESYNC_ERROR_UNKNOWN; }
}

WAVESYNC_API WaveSyncResult wavesync_get_status(
    WaveSyncEngine engine,
    WaveSyncEngineStatus* out_status
) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;

    try {
        return static_cast<Engine*>(engine)->get_status(out_status);
    } catch (...) {
        return WAVESYNC_ERROR_UNKNOWN;
    }
}

WAVESYNC_API WaveSyncResult wavesync_set_device_event_callback(
    WaveSyncEngine engine,
    WaveSyncDeviceEventCallback callback
) {
    if (!engine) return WAVESYNC_ERROR_INVALID_ARG;

    try {
        static_cast<Engine*>(engine)->set_device_event_callback(callback);
        return WAVESYNC_OK;
    } catch (...) {
        return WAVESYNC_ERROR_UNKNOWN;
    }
}
