cmake_minimum_required(VERSION 3.20)
project(ProPlayerNative C CXX)

set(CMAKE_C_STANDARD 11)
set(CMAKE_C_STANDARD_REQUIRED ON)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# Root of a shared ffmpeg build (include/ lib/ bin/).
set(FFMPEG_DIR "${CMAKE_CURRENT_SOURCE_DIR}/third_party/ffmpeg" CACHE PATH "ffmpeg shared build root")

add_subdirectory(third_party/ffshim)
add_subdirectory(third_party/thumbhandler)
