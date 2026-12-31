/*
 * ffshim - minimal, ABI-stable C facade over libavformat/libavcodec.
 *
 * The C# side never sees ffmpeg structs, so the app keeps building and
 * running when ffmpeg internals change between major versions.
 */
#ifndef FFSHIM_H
#define FFSHIM_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#ifdef FFSHIM_EXPORTS
#define FFSHIM_API __declspec(dllexport)
#else
#define FFSHIM_API __declspec(dllimport)
#endif

typedef struct FFPInfo {
    int32_t width;
    int32_t height;
    int32_t pix_fmt;        /* AVPixelFormat of decoded frames */
    int32_t bit_depth;      /* bits per component of the decoded format */
    int32_t has_alpha;      /* decoded format carries a real alpha plane */
    int32_t color_space;    /* AVColorSpace, may be AVCOL_SPC_UNSPECIFIED */
    int32_t color_range;    /* AVColorRange */
    int32_t color_primaries;
    int32_t color_trc;
    int32_t is_hdr;         /* PQ or HLG */
    int32_t rotation;       /* 0, 90, 180, 270 - already normalised */
    int32_t interlaced;     /* 0 progressive, 1 interlaced/mixed */
    int32_t nb_video_streams;
    int32_t nb_audio_streams;
    double  fps;            /* nominal frame rate */
    int64_t duration_us;    /* container duration, -1 unknown */
    int64_t start_time_us;
    int64_t frame_count;    /* -1 unknown */
    char    codec[64];
    char    format[64];
    int32_t hw;             /* 1 when frames are decoded on the GPU */
} FFPInfo;

typedef struct FFPFrame {
    const uint8_t* data[4];
    int32_t  linesize[4];
    int32_t  width;
    int32_t  height;
    int32_t  pix_fmt;
    int32_t  key_frame;
    int32_t  color_space;
    int32_t  color_range;
    int32_t  color_primaries;
    int32_t  color_trc;
    int64_t  pts_us;        /* presentation time in microseconds, may be AV_NOPTS_VALUE */
    int64_t  duration_us;

    /* Renderer-facing layout, derived by the shim so the C# side never
     * needs to know AVPixelFormat values. */
    int32_t  layout;        /* 0 = planar YUV/gray, 1 = packed RGBA8 */
    int32_t  plane_count;
    int32_t  subsample_w;   /* chroma horizontal subsampling (1,2,4) */
    int32_t  subsample_h;
    int32_t  depth;         /* bits per component: 8, 10, 12, 16 */
    int32_t  has_alpha;     /* alpha plane (YUVA) or RGBA alpha present */
    int32_t  alpha_plane;   /* plane index carrying alpha, -1 if none */
    int32_t  hw;            /* frame came from a hardware decoder */
} FFPFrame;

typedef struct FFPAudioFormat {
    int32_t sample_rate;
    int32_t channels;
    int32_t is_float;       /* always 1 for now: we output f32le interleaved */
    int32_t reserved;
} FFPAudioFormat;

FFSHIM_API void* ffp_create(void);
FFSHIM_API void  ffp_destroy(void* h);

/* Open a file. Path must be UTF-8. hw: try D3D11VA hardware decoding.
 * Returns 0 on success, negative AVERROR on failure. */
FFSHIM_API int32_t ffp_open(void* h, const char* utf8_path, int32_t hw);
FFSHIM_API void    ffp_close(void* h);

FFSHIM_API int32_t ffp_get_info(void* h, FFPInfo* out);
FFSHIM_API const char* ffp_last_error(void* h);

/* Pull the next decoded video frame.
 *  1  - frame produced (valid until the next ffp_next_frame call)
 *  0  - end of file
 * <0  - error */
FFSHIM_API int32_t ffp_next_frame(void* h, FFPFrame* out);

/* Seek to the given presentation time. Returns 0 on success. */
FFSHIM_API int32_t ffp_seek_us(void* h, int64_t us);

/* Decode one audio chunk into f32 interleaved samples.
 * Returns number of frames (per channel) written, 0 on EOF, <0 on error. */
FFSHIM_API int32_t ffp_read_audio(void* h, FFPAudioFormat* fmt, float* out, int32_t max_frames);

/* Presentation timestamp in microseconds of the first output sample returned by
 * the most recent successful ffp_read_audio call (adjusted for swr delay), or -1
 * if unavailable / reset by open, seek, or stream switch. */
FFSHIM_API int64_t ffp_last_audio_pts_us(void* h);

/* Reconfigure audio output format (the shim resamples to it). Call after open. */
FFSHIM_API int32_t ffp_set_audio_output(void* h, int32_t sample_rate, int32_t channels);

/* One selectable stream (audio track, subtitle track, ...). */
typedef struct FFPStreamInfo {
    int32_t index;          /* av stream index */
    int32_t type;           /* 0 = video, 1 = audio, 2 = subtitle */
    int32_t channels;
    int32_t sample_rate;
    int32_t bits;
    int32_t is_default;
    char    codec[32];
    char    language[16];
    char    title[64];
} FFPStreamInfo;

FFSHIM_API int32_t ffp_stream_count(void* h);
FFSHIM_API int32_t ffp_get_stream_info(void* h, int32_t n, FFPStreamInfo* out);

/* Switch the audio decoder to another stream index. Returns 0 on success.
 * Caller must re-apply ffp_set_audio_output afterwards (decoder format changed). */
FFSHIM_API int32_t ffp_select_audio(void* h, int32_t stream_index);

/* Select a text subtitle stream (av stream index), or -1 to disable.
 * Parses all events into memory. Bitmap-only streams (PGS/DVD) are rejected
 * with a negative result. Returns 0 on success. */
FFSHIM_API int32_t ffp_select_subtitle(void* h, int32_t stream_index);

/* Number of parsed subtitle events for the selected stream (0 if none). */
FFSHIM_API int32_t ffp_subtitle_count(void* h);

/* Event n: [start_us, end_us) and UTF-8 plain text (newlines as '\n').
 * Returns 1 on success, 0 if out of range or buffer too small. */
FFSHIM_API int32_t ffp_subtitle_event(void* h, int32_t n, int64_t* start_us, int64_t* end_us,
                                      char* out, int32_t out_size);

/* 1 when the opened file has a video stream, 0 for audio-only files. */
FFSHIM_API int32_t ffp_has_video(void* h);

/* Decode the frame at the given time and scale it into out_w x out_h BGRA.
 * Uses the handle's own decoder, so give the thumbnailer its own handle. */
FFSHIM_API int32_t ffp_grab_bgra(void* h, int64_t us, int32_t out_w, int32_t out_h, uint8_t* out);

/* Read embedded album cover art (AV_DISPOSITION_ATTACHED_PIC) raw image bytes from a file.
 * Pass out == NULL to query the required byte size. Returns byte size (>0) or 0 if none. */
FFSHIM_API int32_t ffp_read_attached_pic(const char* utf8_path, uint8_t* out, int32_t max_bytes);

/* Open only the best audio stream (discarding all video/subtitle packets at demuxer level).
 * Used by background waveform extraction so video packets never accumulate in RAM. */
FFSHIM_API int32_t ffp_open_audio_only(void* h, const char* path);

/* Read embedded ProPlayer markers (JSON tag "proplayer_markers" or container chapters as
 * "CHAPTERS\n<start_us>\t<title>\n...") from a media file.
 * Pass out == NULL to query required byte size (excluding NUL). Returns byte size (>0) or 0 if none. */
FFSHIM_API int32_t ffp_read_embedded_markers(const char* utf8_path, char* out, int32_t max_bytes);

/* Stream-copy remux utf8_src_path into utf8_tmp_path with embedded "proplayer_markers" metadata
 * and standard container chapters (chapters_spec: lines of "<start_us>\t<end_us>\t<title>\n").
 * Pass empty markers_json ("") to clear embedded markers. Returns 0 on success, <0 on error. */
FFSHIM_API int32_t ffp_embed_markers(const char* utf8_src_path, const char* utf8_tmp_path,
                                     const char* markers_json, const char* chapters_spec);

#ifdef __cplusplus
}
#endif

#endif /* FFSHIM_H */
