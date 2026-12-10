// A plugin-like DLL: links lhwm-cpp-wrapper.lib as the NZXT plugins do, so it becomes a mixed
// native/.NET image loaded into a native host (tst_cppwrapper.exe stands for OpenRGB.exe).
// Built twice with /EHa (the plugins' setting) and once with /EHsc.
#include "lhwm-cpp-wrapper.h"
#include <windows.h>
#include <string>

#define STUB_API extern "C" __declspec(dllexport)

STUB_API float stub_value(const char* id)
{
    return LHWM::GetSensorValue(id);
}

STUB_API int stub_value_caught(const char* id, float* out)
{
    try { *out = LHWM::GetSensorValue(id); return 1; }
    catch (...) { return 0; }
}

STUB_API int stub_set_caught(const char* id, float v)
{
    try { LHWM::SetControlValue(id, v); return 1; }
    catch (...) { return 0; }
}

STUB_API int stub_default_caught(const char* id)
{
    try { LHWM::SetControlDefault(id); return 1; }
    catch (...) { return 0; }
}

STUB_API int stub_map_caught(int* hardware, int* sensors)
{
    try {
        const auto map = LHWM::GetHardwareSensorMap();
        *hardware = int(map.size());
        *sensors = 0;
        for (const auto& hw : map) *sensors += int(hw.second.size());
        return 1;
    } catch (...) { return 0; }
}

static double nowNs()
{
    LARGE_INTEGER f, c;
    QueryPerformanceFrequency(&f);
    QueryPerformanceCounter(&c);
    return double(c.QuadPart) * 1e9 / double(f.QuadPart);
}

// ns per call, the way the plugins call it: LHWM::GetSensorValue(id.toStdString()).
STUB_API double stub_cost_value(const char* id, int n)
{
    const std::string s(id);
    volatile float sink = 0.f;
    for (int i = 0; i < 1000; ++i) sink = sink + LHWM::GetSensorValue(s);
    const double t0 = nowNs();
    for (int i = 0; i < n; ++i) sink = sink + LHWM::GetSensorValue(s);
    return (nowNs() - t0) / n;
}

STUB_API double stub_cost_map(int n)
{
    size_t sink = 0;
    sink += LHWM::GetHardwareSensorMap().size();
    const double t0 = nowNs();
    for (int i = 0; i < n; ++i) sink += LHWM::GetHardwareSensorMap().size();
    return sink ? (nowNs() - t0) / n : -1.0;
}
