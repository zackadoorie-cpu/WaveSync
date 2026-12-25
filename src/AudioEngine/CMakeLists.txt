# WaveSync Audio Engine — C++ WASAPI Library
cmake_minimum_required(VERSION 3.20)
project(WaveSyncEngine VERSION 1.1.1 LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# ── Sources ─────────────────────────────────────────────────
set(ENGINE_SOURCES
    src/api.cpp
    src/calibration/mic_check.cpp
    src/calibration/speaker_probe.cpp
    src/core/engine.cpp
    src/devices/device_manager.cpp
    src/devices/notification_client.cpp
    src/capture/loopback_capture.cpp
    src/output/output_device.cpp
    src/buffer/ring_buffer.cpp
)

# ── Shared Library ──────────────────────────────────────────
add_library(WaveSyncEngine SHARED ${ENGINE_SOURCES})

target_include_directories(WaveSyncEngine
    PUBLIC  include
    PRIVATE src
)

target_compile_definitions(WaveSyncEngine PRIVATE WAVESYNC_EXPORTS)

# ── Windows Libraries (WASAPI / Core Audio) ─────────────────
target_link_libraries(WaveSyncEngine PRIVATE
    ole32           # COM runtime
    uuid            # COM interface IIDs
    winmm           # Multimedia timers
    avrt            # Real-time thread priority
    ksuser          # Audio format GUIDs
)

# ── Compiler Warnings ───────────────────────────────────────
if(MSVC)
    target_compile_options(WaveSyncEngine PRIVATE /W4 /WX-)
else()
    target_compile_options(WaveSyncEngine PRIVATE -Wall -Wextra -Wpedantic)
    target_link_options(WaveSyncEngine PRIVATE -static -static-libgcc -static-libstdc++)
endif()

# ── Output ──────────────────────────────────────────────────
set_target_properties(WaveSyncEngine PROPERTIES
    PREFIX ""
    OUTPUT_NAME "WaveSyncEngine"
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/bin"
    LIBRARY_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/bin"
    ARCHIVE_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/lib"
)

# ── Install ─────────────────────────────────────────────────
install(TARGETS WaveSyncEngine
    RUNTIME DESTINATION bin
    LIBRARY DESTINATION lib
    ARCHIVE DESTINATION lib
)
install(FILES include/wavesync_engine.h DESTINATION include)

# ── Unit tests ──────────────────────────────────────────────
enable_testing()
add_executable(WaveSyncRingBufferTests
    tests/ring_buffer_tests.cpp
    src/buffer/ring_buffer.cpp
)
target_include_directories(WaveSyncRingBufferTests PRIVATE src include)
add_test(NAME RingBufferTests COMMAND WaveSyncRingBufferTests)
set_target_properties(WaveSyncRingBufferTests PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/bin"
)

add_executable(WaveSyncSpeakerFilterTests tests/speaker_filter_tests.cpp)
target_include_directories(WaveSyncSpeakerFilterTests PRIVATE src)
add_test(NAME SpeakerFilterTests COMMAND WaveSyncSpeakerFilterTests)

add_executable(WaveSyncToneEqTests tests/tone_eq_tests.cpp)
target_include_directories(WaveSyncToneEqTests PRIVATE src)
add_test(NAME ToneEqTests COMMAND WaveSyncToneEqTests)

add_executable(WaveSyncDynamicsTests tests/dynamics_tests.cpp)
target_include_directories(WaveSyncDynamicsTests PRIVATE src)
add_test(NAME DynamicsTests COMMAND WaveSyncDynamicsTests)

add_executable(WaveSyncLoudnessTests tests/loudness_tests.cpp)
target_include_directories(WaveSyncLoudnessTests PRIVATE src)
add_test(NAME LoudnessTests COMMAND WaveSyncLoudnessTests)

add_executable(WaveSyncRoutingTests tests/routing_tests.cpp)
target_include_directories(WaveSyncRoutingTests PRIVATE src)
add_test(NAME RoutingTests COMMAND WaveSyncRoutingTests)

add_executable(WaveSyncAcousticAlignmentTests tests/acoustic_alignment_tests.cpp)
target_include_directories(WaveSyncAcousticAlignmentTests PRIVATE src)
add_test(NAME AcousticAlignmentTests COMMAND WaveSyncAcousticAlignmentTests)

add_executable(WaveSyncMicMetricsTests tests/mic_metrics_tests.cpp)
target_include_directories(WaveSyncMicMetricsTests PRIVATE src)
add_test(NAME MicMetricsTests COMMAND WaveSyncMicMetricsTests)

add_executable(WaveSyncRenderProbeTests tests/render_probe_tests.cpp)
target_include_directories(WaveSyncRenderProbeTests PRIVATE src)
add_test(NAME RenderProbeTests COMMAND WaveSyncRenderProbeTests)

add_executable(WaveSyncMeasurementWindowTests tests/measurement_window_tests.cpp)
target_include_directories(WaveSyncMeasurementWindowTests PRIVATE src)
add_test(NAME MeasurementWindowTests COMMAND WaveSyncMeasurementWindowTests)

add_executable(WaveSyncManagedProbeGuardTests tests/managed_probe_guard_tests.cpp)
target_include_directories(WaveSyncManagedProbeGuardTests PRIVATE src)
add_test(NAME ManagedProbeGuardTests COMMAND WaveSyncManagedProbeGuardTests)

add_executable(WaveSyncPlaybackStressTests tests/playback_stress_tests.cpp src/buffer/ring_buffer.cpp)
target_include_directories(WaveSyncPlaybackStressTests PRIVATE src)
add_test(NAME PlaybackStressTests COMMAND WaveSyncPlaybackStressTests)
set_tests_properties(PlaybackStressTests PROPERTIES TIMEOUT 120)
