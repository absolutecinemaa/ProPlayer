add_library(ffshim SHARED ffshim.c)

target_include_directories(ffshim PRIVATE "${FFMPEG_DIR}/include")
target_link_directories(ffshim PRIVATE "${FFMPEG_DIR}/lib")
target_link_libraries(ffshim PRIVATE avformat avcodec avutil swresample swscale)

set_target_properties(ffshim PROPERTIES PREFIX "" OUTPUT_NAME "ffshim")

if (MSVC)
    target_compile_options(ffshim PRIVATE /W3 /O2 /utf-8)
    target_compile_definitions(ffshim PRIVATE _CRT_SECURE_NO_WARNINGS)
endif()
