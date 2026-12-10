// Native host standing in for OpenRGB.exe: loads plugin-like DLLs that link lhwm-cpp-wrapper.lib
// and runs them against the fake lhwm-wrapper.dll (no LibreHardwareMonitor, no hardware).
// Exit code = number of failed checks. Crash scenarios run in child processes (this exe, argv[1]).
#include <windows.h>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>

using ValueFn   = float  (*)(const char*);
using CaughtFn  = int    (*)(const char*, float*);
using SetFn     = int    (*)(const char*, float);
using DefaultFn = int    (*)(const char*);
using MapFn     = int    (*)(int*, int*);
using CostFn    = double (*)(const char*, int);
using MapCostFn = double (*)(int);

static int failures = 0;

static void check(bool ok, const char* what)
{
    if (!ok) { ++failures; std::printf("    FAIL: %s\n", what); }
}

static HMODULE load(const char* dll)
{
    HMODULE h = LoadLibraryA(dll);
    if (!h) { std::printf("    cannot load %s (error %lu)\n", dll, GetLastError()); std::exit(100); }
    return h;
}

template <class F> static F fn(HMODULE h, const char* name)
{
    return reinterpret_cast<F>(GetProcAddress(h, name));
}

static void setEnv(const char* k, const char* v) { SetEnvironmentVariableA(k, v); }

// Runs "this.exe <mode> [arg]" and returns its exit code.
static DWORD runChild(const char* mode, const std::string& arg = std::string())
{
    char exe[MAX_PATH];
    GetModuleFileNameA(nullptr, exe, MAX_PATH);
    std::string cmd = std::string("\"") + exe + "\" " + mode + (arg.empty() ? "" : " \"" + arg + "\"");
    STARTUPINFOA si{}; si.cb = sizeof(si);
    PROCESS_INFORMATION pi{};
    if (!CreateProcessA(nullptr, &cmd[0], nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi))
        return 0xFFFFFFFF;
    if (WaitForSingleObject(pi.hProcess, 60000) != WAIT_OBJECT_0) TerminateProcess(pi.hProcess, 0xDEAD);
    DWORD code = 0;
    GetExitCodeProcess(pi.hProcess, &code);
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return code;
}

static int child(const char* mode, const char* arg)
{
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);   // no WER dialog for the expected crash
    if (std::strcmp(mode, "child-uncaught") == 0) {
        auto value = fn<ValueFn>(load("plugin_a.dll"), "stub_value");
        setEnv("LHWM_FAKE_THROW", "1");
        value("/x");                                // no catch anywhere: the host process dies
        return 0;
    }
    if (std::strcmp(mode, "child-ehsc") == 0) {
        auto caught = fn<CaughtFn>(load("plugin_ehsc.dll"), "stub_value_caught");
        setEnv("LHWM_FAKE_THROW", "1");
        float v = 0.f;
        caught("/x", &v);                           // catch (...) built with /EHsc
        return 0;
    }
    if (std::strcmp(mode, "child-exit") == 0 || std::strcmp(mode, "child-exit-unload") == 0) {
        setEnv("LHWM_FAKE_EXIT_MARKER", arg);
        HMODULE h = load("plugin_a.dll");
        float v = 0.f;
        fn<CaughtFn>(h, "stub_value_caught")("/x", &v);
        if (std::strcmp(mode, "child-exit-unload") == 0) FreeLibrary(h);   // QPluginLoader::unload()
        return 0;                                   // normal exit, like OpenRGB after UnloadPlugins()
    }
    return 99;
}

int main(int argc, char** argv)
{
    if (argc > 1) return child(argv[1], argc > 2 ? argv[2] : "");

    HMODULE a = load("plugin_a.dll");
    HMODULE b = load("plugin_b.dll");
    float v = 0.f;
    int hw = 0, sensors = 0;

    std::printf("calls_reach_the_fake\n");
    setEnv("LHWM_FAKE_MAP_SIZE", "12");
    check(fn<CaughtFn>(a, "stub_value_caught")("/hw/0/temperature/0", &v) == 1 && v == 42.f, "GetSensorValue");
    check(fn<MapFn>(a, "stub_map_caught")(&hw, &sensors) == 1 && hw == 6 && sensors == 12, "GetHardwareSensorMap");

    std::printf("managed_exception_crosses_the_wrapper_and_is_caught_with_EHa\n");
    setEnv("LHWM_FAKE_THROW", "1");
    check(fn<CaughtFn>(a, "stub_value_caught")("/x", &v) == 0, "GetSensorValue exception caught");
    check(fn<SetFn>(a, "stub_set_caught")("/x", 50.f) == 0, "SetControlValue exception caught");
    check(fn<DefaultFn>(a, "stub_default_caught")("/x") == 0, "SetControlDefault exception caught");
    check(fn<MapFn>(a, "stub_map_caught")(&hw, &sensors) == 0, "GetHardwareSensorMap exception caught");
    setEnv("LHWM_FAKE_THROW", nullptr);
    check(fn<CaughtFn>(a, "stub_value_caught")("/x", &v) == 1 && v == 42.f, "calls work again after a caught exception");

    std::printf("uncaught_managed_exception_kills_the_host\n");
    DWORD code = runChild("child-uncaught");
    std::printf("    info: exit code 0x%08lX\n", code);
    check(code == 0xE0434352, "host process ends with the CLR exception code");

    std::printf("catch_all_built_with_EHsc_does_not_catch_it\n");
    code = runChild("child-ehsc");
    std::printf("    info: exit code 0x%08lX\n", code);
    check(code == 0xE0434352, "catch (...) under /EHsc lets the CLR exception through");

    std::printf("both_plugins_share_one_wrapper_instance\n");
    float ia = 0.f, ib = 0.f, n = 0.f;
    fn<CaughtFn>(a, "stub_value_caught")("__instance", &ia);
    fn<CaughtFn>(b, "stub_value_caught")("__instance", &ib);
    fn<CaughtFn>(b, "stub_value_caught")("__constructions", &n);
    check(ia == ib, "same LHWMWrapper object seen from plugin_a and plugin_b");
    check(n == 1.f, "one LHWMWrapper built for the process");

    std::printf("process_exit_handlers\n");
    char tmp[MAX_PATH];
    GetTempPathA(MAX_PATH, tmp);
    for (const char* mode : { "child-exit", "child-exit-unload" }) {
        const std::string marker = std::string(tmp) + "lhwm-exit-marker.txt";
        DeleteFileA(marker.c_str());
        code = runChild(mode, marker);
        const bool ran = GetFileAttributesA(marker.c_str()) != INVALID_FILE_ATTRIBUTES;
        std::printf("    info: %s -> exit 0x%lX, AppDomain.ProcessExit ran: %s\n", mode, code, ran ? "yes" : "no");
        check(code == 0, "child exits normally");
        DeleteFileA(marker.c_str());
    }

    std::printf("call_cost\n");
    const double ns = fn<CostFn>(a, "stub_cost_value")("/lpc/nct6799d/0/control/0", 200000);
    setEnv("LHWM_FAKE_MAP_SIZE", "300");
    const double mapNs = fn<MapCostFn>(a, "stub_cost_map")(50);
    std::printf("    info: GetSensorValue through the wrapper %.0f ns/call; GetHardwareSensorMap (300 sensors) %.2f ms/call\n",
                ns, mapNs / 1e6);

    std::printf(failures == 0 ? "ALL PASSED\n" : "%d FAILURE(S)\n", failures);
    return failures;
}
