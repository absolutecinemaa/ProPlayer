add_library(ProPlayerThumb SHARED
    ProPlayerThumb.cpp
    ProPlayerThumb.def
)

target_include_directories(ProPlayerThumb PRIVATE "${CMAKE_SOURCE_DIR}/third_party/ffshim")
target_link_libraries(ProPlayerThumb PRIVATE
    ole32
    shell32
    shlwapi
    gdi32
    windowscodecs
    uuid
)

set_target_properties(ProPlayerThumb PROPERTIES
    PREFIX ""
    OUTPUT_NAME "ProPlayerThumb"
)

if (MSVC)
    target_compile_options(ProPlayerThumb PRIVATE /W3 /O2 /utf-8 /EHsc)
    target_compile_definitions(ProPlayerThumb PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
endif()
