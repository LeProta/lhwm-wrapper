# Tests of lhwm-cpp-wrapper.lib inside a native host, against a fake lhwm-wrapper.dll
# (fake/, same identity and signatures, no LibreHardwareMonitor): nothing reads or drives hardware.
#   cmake -S tests/cpp-wrapper -B <build> -G Ninja && cmake --build <build> && ctest --test-dir <build>
# LHWM_CPP_LIB defaults to the library committed in this repository, which the plugins embed.
cmake_minimum_required(VERSION 3.16)
set(CMAKE_BUILD_TYPE Release CACHE STRING "" FORCE)
project(LhwmCppWrapperTests LANGUAGES CXX)

set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreadedDLL")   # the library is built with /MD
set(LHWM_CPP_DIR "${CMAKE_CURRENT_SOURCE_DIR}/../../lhwm-cpp-wrapper/lhwm-cpp-wrapper")
set(LHWM_CPP_LIB "${LHWM_CPP_DIR}/x64/Release/lhwm-cpp-wrapper.lib" CACHE FILEPATH "lhwm-cpp-wrapper.lib under test")

find_program(DOTNET dotnet REQUIRED)
set(FAKE_OUT "${CMAKE_CURRENT_BINARY_DIR}/fake")
add_custom_command(OUTPUT "${CMAKE_CURRENT_BINARY_DIR}/lhwm-wrapper.dll"
    COMMAND "${DOTNET}" build "${CMAKE_CURRENT_SOURCE_DIR}/fake/fake-lhwm-wrapper.csproj" -c Release -nologo
            -o "${FAKE_OUT}" "-p:BaseIntermediateOutputPath=${FAKE_OUT}-obj/"
    COMMAND "${CMAKE_COMMAND}" -E copy "${FAKE_OUT}/lhwm-wrapper.dll" "${CMAKE_CURRENT_BINARY_DIR}/lhwm-wrapper.dll"
    DEPENDS fake/FakeLhwmWrapper.cs fake/fake-lhwm-wrapper.csproj
    VERBATIM)
add_custom_target(fake_lhwm_wrapper ALL DEPENDS "${CMAKE_CURRENT_BINARY_DIR}/lhwm-wrapper.dll")

foreach(_stub plugin_a plugin_b plugin_ehsc)
    add_library(${_stub} SHARED plugin_stub.cpp)
    target_include_directories(${_stub} PRIVATE "${LHWM_CPP_DIR}")
    target_link_libraries(${_stub} PRIVATE "${LHWM_CPP_LIB}")
    add_dependencies(${_stub} fake_lhwm_wrapper)
endforeach()
target_compile_options(plugin_a PRIVATE /EHa)       # the plugins' setting
target_compile_options(plugin_b PRIVATE /EHa)
target_compile_options(plugin_ehsc PRIVATE /EHsc)

add_executable(tst_cppwrapper tst_cppwrapper.cpp)
add_dependencies(tst_cppwrapper plugin_a plugin_b plugin_ehsc)

enable_testing()
add_test(NAME tst_cppwrapper COMMAND tst_cppwrapper WORKING_DIRECTORY "${CMAKE_CURRENT_BINARY_DIR}")
