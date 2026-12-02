#pragma once
#include <string_view>

namespace wavesync::routing {
// Capture and render must never target the same endpoint, even while
// Windows is changing its default. A managed session must not follow a
// changed default or silently fall back to an audible physical source.
constexpr bool source_allowed(std::wstring_view expected, std::wstring_view current, bool active) noexcept {
    return !current.empty() && active && (expected.empty() || expected == current);
}
constexpr bool output_allowed(std::wstring_view output, std::wstring_view captured, std::wstring_view current) noexcept {
    return !output.empty() && !captured.empty() && output != captured && output != current;
}
}
