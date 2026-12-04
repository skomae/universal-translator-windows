# M0 native spike: build bergamot-translator + marian-nmt into a single
# bergamot_translator.dll exporting one plain-C symbol `translate`.
#
# bergamot-translator is checked out as a git submodule at ./bergamot-translator
# (see .gitmodules). It in turn pulls marian-dev, ssplit-cpp and friends.
cmake_minimum_required(VERSION 3.16)
project(universal_translator_native CXX C)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# --- One CRT for the whole build ----------------------------------------------
# marian-dev compiles with /MT (static CRT) inside its own directory scope, and
# vcpkg deps here are x64-windows-static (/MT), but bergamot's own src/ and app/
# targets otherwise fall back to CMake's default /MD — producing __imp_ (dynamic
# CRT import) unresolved externals at the final link. Force a static CRT on
# every target so marian, bergamot and the vcpkg deps all agree.
if(MSVC)
  set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
endif()

# --- Tune bergamot/marian for a lean library-only build ----------------------
# Build only the marian library (skip marian-decoder/train/server CLI tools) so
# the CI compile stays fast. Tests and CUDA are off.
set(COMPILE_LIBRARY_ONLY ON CACHE BOOL "Build marian library only" FORCE)
set(COMPILE_CUDA OFF CACHE BOOL "No CUDA" FORCE)
set(COMPILE_TESTS OFF CACHE BOOL "No bergamot tests" FORCE)
set(COMPILE_UNIT_TESTS OFF CACHE BOOL "No unit tests" FORCE)
set(USE_STATIC_LIBS ON CACHE BOOL "Link deps statically" FORCE)

# bergamot-translator's own CMakeLists already forces these cache variables
# (COMPILE_CUDA=OFF, USE_SENTENCEPIECE=ON, USE_STATIC_LIBS=ON,
#  SSPLIT_COMPILE_LIBRARY_ONLY=ON). Re-declaring here is belt-and-suspenders.
add_subdirectory(bergamot-translator)

# --- Our thin P/Invoke wrapper ----------------------------------------------
add_library(bergamot_translator SHARED bergamot_translator.cpp)
target_link_libraries(bergamot_translator PRIVATE bergamot-translator)

set_target_properties(bergamot_translator PROPERTIES
  OUTPUT_NAME "bergamot_translator"
  WINDOWS_EXPORT_ALL_SYMBOLS OFF)

if(MSVC)
  # marian/bergamot are compiled with /GL (whole-program optimization); the
  # final link of the DLL must run /LTCG to consume those IL objects.
  target_link_options(bergamot_translator PRIVATE "/LTCG:incremental")
endif()
