cmake_minimum_required(VERSION 3.24)
project(monoeq-engine LANGUAGES C CXX RC)

set(CMAKE_CXX_STANDARD 17)
# Static runtime: audiodg.exe must not depend on an installed Visual C++ package.
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

# FFTW (GPL-2.0-or-later), used by GraphicEQ.
include(FetchContent)
set(CMAKE_POLICY_VERSION_MINIMUM 3.5)
set(CMAKE_POLICY_DEFAULT_CMP0077 NEW)
set(CMAKE_POLICY_DEFAULT_CMP0091 NEW)
set(BUILD_SHARED_LIBS OFF)
set(BUILD_TESTS OFF)
set(ENABLE_FLOAT ON)
set(ENABLE_THREADS ON) # for fftwf_make_planner_thread_safe
set(WITH_COMBINED_THREADS ON)
set(ENABLE_SSE2 ON)
set(ENABLE_AVX2 ON) # chosen at run time by CPU
FetchContent_Declare(fftw
  URL https://www.fftw.org/fftw-3.3.10.tar.gz
  URL_HASH SHA256=56c932549852cddcfafdab3820b0200c7742675be92179e59e6215b340e26467
  EXCLUDE_FROM_ALL)
FetchContent_MakeAvailable(fftw)

file(GLOB COMMON_SOURCES CONFIGURE_DEPENDS
  *.cpp filters/*.cpp helpers/*.cpp libHybridConv-0.1.1/*.cpp)
# Built per target, because USE_WINDDK selects its allocator.
list(REMOVE_ITEM COMMON_SOURCES ${CMAKE_CURRENT_SOURCE_DIR}/helpers/MemoryHelper.cpp)

add_library(common STATIC ${COMMON_SOURCES})
# The microphone chain, built by build.ps1 before this.
set(DSP_LIBRARY ${CMAKE_CURRENT_SOURCE_DIR}/dsp/target/release/monoeq_dsp.lib)
target_include_directories(common PUBLIC . ${fftw_SOURCE_DIR}/api)
target_compile_definitions(common PUBLIC UNICODE _UNICODE WIN32)
file(TO_NATIVE_PATH "${CMAKE_CURRENT_SOURCE_DIR}/" SOURCE_PREFIX)
# d1trimfile keeps the build PC's folder names out of the log messages in the DLL.
target_compile_options(common PUBLIC /EHsc /fp:fast "/d1trimfile:${SOURCE_PREFIX}")
target_link_libraries(common PUBLIC fftw3f shlwapi authz crypt32 version ole32 advapi32 shell32 user32
  ${DSP_LIBRARY} ntdll userenv ws2_32 bcrypt synchronization)
# The two FFTW files that put their own path into the DLL.
set_property(SOURCE ${fftw_SOURCE_DIR}/kernel/alloc.c ${fftw_SOURCE_DIR}/kernel/planner.c
  TARGET_DIRECTORY fftw3f APPEND PROPERTY COMPILE_OPTIONS "/d1trimfile:${SOURCE_PREFIX}")

add_library(monoeq-engine SHARED helpers/MemoryHelper.cpp
  EqualizerAPO/ClassFactory.cpp EqualizerAPO/DllMain.cpp EqualizerAPO/EqualizerAPO.cpp
  EqualizerAPO/EqualizerAPO.def EqualizerAPO/monoeq-engine.rc)
target_compile_definitions(monoeq-engine PRIVATE USE_WINDDK)
target_link_libraries(monoeq-engine PRIVATE common
  audioeng audiobaseprocessingobject audiomediatypecrt legacy_stdio_definitions wmcodecdspuuid)
# The Windows SDK library names ATL as a default library but uses nothing from it.
target_link_options(monoeq-engine PRIVATE /NODEFAULTLIB:atls.lib)

# Offline test tool, not shipped.
add_executable(Benchmark helpers/MemoryHelper.cpp Benchmark/Benchmark.cpp)
target_link_libraries(Benchmark PRIVATE common winmm)
add_dependencies(Benchmark monoeq-engine)
