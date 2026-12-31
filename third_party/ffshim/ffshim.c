#define FFSHIM_EXPORTS
#include "ffshim.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include <libavformat/avformat.h>
#include <libavcodec/avcodec.h>
#include <libavutil/imgutils.h>
#include <libavutil/avstring.h>
#include <libavutil/pixdesc.h>
#include <libavutil/opt.h>
#include <libavutil/display.h>
#include <libavutil/channel_layout.h>
#include <libavutil/hwcontext.h>
#include <libavutil/dict.h>
#include <libswresample/swresample.h>
#include <libswscale/swscale.h>

_Static_assert(AVERROR(EAGAIN) == -11, "VideoPlayer.cs assumes AVERROR(EAGAIN) == -11");

/* ------------------------------------------------------------------ */
/* tiny packet queue                                                   */
/* ------------------------------------------------------------------ */

typedef struct PktQ {
    AVPacket** items;
    int cap;
    int head;
    int count;
} PktQ;

static int pktq_push(PktQ* q, AVPacket* pkt)
{
    if (q->count == q->cap) {
        int ncap = q->cap ? q->cap * 2 : 32;
        AVPacket** n = (AVPacket**)malloc((size_t)ncap * sizeof(AVPacket*));
        if (!n) return AVERROR(ENOMEM);
        /* compaction: queue becomes linear from index 0, ring order preserved */
        for (int i = 0; i < q->count; i++)
            n[i] = q->items[(q->head + i) % q->cap];
        free(q->items);
        q->items = n;
        q->cap = ncap;
        q->head = 0;
    }
    q->items[(q->head + q->count) % q->cap] = pkt;
    q->count++;
    return 0;
}

static AVPacket* pktq_pop(PktQ* q)
{
    if (q->count == 0) return NULL;
    AVPacket* p = q->items[q->head];
    q->head = (q->head + 1) % q->cap;
    q->count--;
    return p;
}

static void pktq_clear(PktQ* q)
{
    AVPacket* p;
    while ((p = pktq_pop(q)) != NULL) av_packet_free(&p);
}

static void pktq_destroy(PktQ* q)
{
    pktq_clear(q);
    free(q->items);
    q->items = NULL;
    q->cap = q->head = q->count = 0;
}

/* ------------------------------------------------------------------ */

typedef struct SubEvent {
    int64_t start_us;
    int64_t end_us;
    char*   text;
} SubEvent;

typedef struct FFP {
    AVFormatContext* fmt;
    AVCodecContext*  vdec;
    AVCodecContext*  adec;
    AVFrame*         vframe;
    AVFrame*         sw_frame;   /* CPU copy of a hardware frame */
    AVFrame*         aframe;
    AVFrame*         oframe;     /* conversion target, when the source layout is unsupported */
    struct SwsContext* sws_conv;
    struct SwsContext* sws_thumb;
    int hw_active;
    int hw_failed;
    AVPacket*        pkt;
    AVPacket*        pending_vpkt;
    AVPacket*        pending_apkt;
    struct SwrContext* swr;

    PktQ vq;
    PktQ aq;

    int vstream;
    int astream;
    int demux_eof;
    int video_eof;
    int audio_eof;
    int has_frame;

    int64_t last_pts_us;
    int64_t last_audio_pts_us;
    int64_t last_audio_end_pts_us;
    int64_t video_skip_until_us;
    int     video_skip_count;
    int64_t audio_skip_until_us;
    int in_fmt;
    int out_fmt;
    char err[512];

    SubEvent* subs;
    int32_t   sub_count;
    int32_t   sstream;
    char*     path;        /* stored UTF-8 path for the subtitle temp context */

    FFPInfo info;
    FFPAudioFormat afmt;
    AVChannelLayout afmt_layout;
} FFP;

static void subs_clear(FFP* f)
{
    if (!f) return;
    if (f->subs) {
        for (int32_t i = 0; i < f->sub_count; i++) {
            free(f->subs[i].text);
            f->subs[i].text = NULL;
        }
        free(f->subs);
        f->subs = NULL;
    }
    f->sub_count = 0;
}

static int32_t setup_audio_swr(FFP* f)
{
    if (!f->adec) return AVERROR(EINVAL);
    swr_free(&f->swr);
    av_channel_layout_uninit(&f->afmt_layout);
    memset(&f->afmt_layout, 0, sizeof(f->afmt_layout));
    av_channel_layout_default(&f->afmt_layout, 2);
    f->afmt.sample_rate = 48000;
    f->afmt.channels = 2;
    f->afmt.is_float = 1;
    f->afmt.reserved = 0;

    int ret = swr_alloc_set_opts2(&f->swr,
                                  &f->afmt_layout, AV_SAMPLE_FMT_FLT, f->afmt.sample_rate,
                                  &f->adec->ch_layout, f->adec->sample_fmt, f->adec->sample_rate,
                                  0, NULL);
    if (ret < 0) { swr_free(&f->swr); return ret; }
    ret = swr_init(f->swr);
    if (ret < 0) { swr_free(&f->swr); return ret; }
    return 0;
}

static void set_err(FFP* f, int code)
{
    if (code < 0) av_strerror(code, f->err, sizeof(f->err));
    else f->err[0] = 0;
}

static void fill_color(FFP* f, int* cs, int* cr, int* cp, int* trc, int pix_fmt)
{
    *cs = f->vdec ? f->vdec->colorspace : AVCOL_SPC_UNSPECIFIED;
    *cr = f->vdec ? f->vdec->color_range : AVCOL_RANGE_UNSPECIFIED;
    *cp = f->vdec ? f->vdec->color_primaries : AVCOL_PRI_UNSPECIFIED;
    *trc = f->vdec ? f->vdec->color_trc : AVCOL_TRC_UNSPECIFIED;
}

void* ffp_create(void)
{
    FFP* f = (FFP*)calloc(1, sizeof(FFP));
    if (!f) return NULL;

    f->vstream = -1;
    f->astream = -1;
    f->sstream = -1;
    f->video_skip_until_us = -1;
    f->audio_skip_until_us = -1;
    f->last_audio_pts_us = -1;
    f->last_audio_end_pts_us = -1;
    f->in_fmt = -1;
    f->out_fmt = -1;
    f->pkt = av_packet_alloc();
    f->vframe = av_frame_alloc();
    f->sw_frame = av_frame_alloc();
    f->aframe = av_frame_alloc();
    f->oframe = av_frame_alloc();
    f->info.duration_us = -1;
    f->info.frame_count = -1;
    if (!f->pkt || !f->vframe || !f->sw_frame || !f->aframe || !f->oframe) {
        ffp_destroy(f);
        return NULL;
    }
    return f;
}

void ffp_destroy(void* h)
{
    FFP* f = (FFP*)h;
    if (!f) return;
    ffp_close(f);
    if (f->pkt) av_packet_free(&f->pkt);
    if (f->vframe) av_frame_free(&f->vframe);
    if (f->sw_frame) av_frame_free(&f->sw_frame);
    if (f->aframe) av_frame_free(&f->aframe);
    if (f->oframe) av_frame_free(&f->oframe);
    sws_freeContext(f->sws_conv);
    f->sws_conv = NULL;
    sws_freeContext(f->sws_thumb);
    f->sws_thumb = NULL;
    pktq_destroy(&f->vq);
    pktq_destroy(&f->aq);
    free(f);
}

static enum AVPixelFormat hw_get_format(AVCodecContext* ctx, const enum AVPixelFormat* pix_fmts)
{
    (void)ctx;
    for (const enum AVPixelFormat* p = pix_fmts; *p != AV_PIX_FMT_NONE; p++) {
        if (*p == AV_PIX_FMT_D3D11) return AV_PIX_FMT_D3D11;
    }
    return AV_PIX_FMT_NONE;
}

/* Raw, cinema, mezzanine, and uncompressed codecs where D3D11VA is unsupported or unstable. */
static int codec_forces_sw(enum AVCodecID id)
{
    switch (id) {
    case AV_CODEC_ID_PRORES:
    case AV_CODEC_ID_PRORES_RAW:
    case AV_CODEC_ID_DNXHD:
    case AV_CODEC_ID_CFHD:
    case AV_CODEC_ID_CRI:
    case AV_CODEC_ID_EXR:
    case AV_CODEC_ID_DPX:
    case AV_CODEC_ID_RAWVIDEO:
    case AV_CODEC_ID_JPEG2000:
    case AV_CODEC_ID_QTRLE:
    case AV_CODEC_ID_V210:
    case AV_CODEC_ID_V210X:
    case AV_CODEC_ID_R210:
    case AV_CODEC_ID_R10K:
        return 1;
    default:
        return 0;
    }
}

static int32_t open_decoder(FFP* f, int stream_index, AVCodecContext** out_dec, int hw)
{
    AVStream* st = f->fmt->streams[stream_index];
    const AVCodec* dec = avcodec_find_decoder(st->codecpar->codec_id);
    if (!dec) {
        snprintf(f->err, sizeof(f->err), "no decoder for codec %s",
                 avcodec_get_name(st->codecpar->codec_id));
        return AVERROR_DECODER_NOT_FOUND;
    }
    AVCodecContext* ctx = avcodec_alloc_context3(dec);
    if (!ctx) return AVERROR(ENOMEM);

    int ret = avcodec_parameters_to_context(ctx, st->codecpar);
    if (ret < 0) { avcodec_free_context(&ctx); return ret; }

    ctx->pkt_timebase = st->time_base;
    ctx->thread_count = 0;   /* auto */
    ctx->thread_type = FF_THREAD_FRAME | FF_THREAD_SLICE;

    int hw_on = 0;
    if (hw && !codec_forces_sw(st->codecpar->codec_id)) {
        for (int i = 0;; i++) {
            const AVCodecHWConfig* cfg = avcodec_get_hw_config(dec, i);
            if (!cfg) break;
            if ((cfg->methods & AV_CODEC_HW_CONFIG_METHOD_HW_DEVICE_CTX) &&
                cfg->device_type == AV_HWDEVICE_TYPE_D3D11VA) {
                if (av_hwdevice_ctx_create(&ctx->hw_device_ctx, AV_HWDEVICE_TYPE_D3D11VA,
                                           NULL, NULL, 0) >= 0) {
                    ctx->get_format = hw_get_format;
                    hw_on = 1;
                }
                break;
            }
        }
    }

    if (st->codecpar->codec_id == AV_CODEC_ID_SVG && ctx->priv_data) {
        av_opt_set_int(ctx->priv_data, "width", 2048, 0);
        av_opt_set_int(ctx->priv_data, "keep_ar", 1, 0);
    }

    ret = avcodec_open2(ctx, dec, NULL);
    if (ret < 0 && hw_on) {
        /* hardware path failed: retry pure software */
        avcodec_free_context(&ctx);
        ctx = avcodec_alloc_context3(dec);
        if (!ctx) return AVERROR(ENOMEM);
        ret = avcodec_parameters_to_context(ctx, st->codecpar);
        if (ret < 0) { avcodec_free_context(&ctx); return ret; }
        ctx->pkt_timebase = st->time_base;
        ctx->thread_count = 0;
        ctx->thread_type = FF_THREAD_FRAME | FF_THREAD_SLICE;
        if (st->codecpar->codec_id == AV_CODEC_ID_SVG && ctx->priv_data) {
        av_opt_set_int(ctx->priv_data, "width", 2048, 0);
        av_opt_set_int(ctx->priv_data, "keep_ar", 1, 0);
    }

    ret = avcodec_open2(ctx, dec, NULL);
    }
    if (ret < 0) {
        avcodec_free_context(&ctx);
        snprintf(f->err, sizeof(f->err), "avcodec_open2 failed: %s", av_err2str(ret));
        return ret;
    }
    *out_dec = ctx;
    return 0;
}

static int32_t open_internal(void* h, const char* path, int32_t hw, int32_t audio_only)
{
    FFP* f = (FFP*)h;
    if (!f || !path) return AVERROR(EINVAL);
    ffp_close(f);

    memset(&f->info, 0, sizeof(f->info));
    f->info.duration_us = -1;
    f->info.frame_count = -1;
    memset(&f->afmt, 0, sizeof(f->afmt));
    f->err[0] = 0;

    int ret = avformat_open_input(&f->fmt, path, NULL, NULL);
    if (ret < 0) { set_err(f, ret); return ret; }

    f->path = av_strdup(path);
    if (!f->path) { ffp_close(f); return AVERROR(ENOMEM); }

    ret = avformat_find_stream_info(f->fmt, NULL);
    if (ret < 0) { set_err(f, ret); ffp_close(f); return ret; }

    /* Skip embedded album art (AV_DISPOSITION_ATTACHED_PIC) so audio files with cover art
     * are opened in audio mode rather than treated as 1-frame video files. */
    f->vstream = -1;
    if (!audio_only) {
        int best_v = av_find_best_stream(f->fmt, AVMEDIA_TYPE_VIDEO, -1, -1, NULL, 0);
        if (best_v >= 0 && !(f->fmt->streams[best_v]->disposition & AV_DISPOSITION_ATTACHED_PIC)) {
            f->vstream = best_v;
        } else {
            for (unsigned i = 0; i < f->fmt->nb_streams; i++) {
                AVStream* st = f->fmt->streams[i];
                if (st->codecpar->codec_type == AVMEDIA_TYPE_VIDEO &&
                    !(st->disposition & AV_DISPOSITION_ATTACHED_PIC)) {
                    f->vstream = (int)i;
                    break;
                }
            }
        }
    }
    f->astream = av_find_best_stream(f->fmt, AVMEDIA_TYPE_AUDIO, -1, -1, NULL, 0);
    if (audio_only) {
        /* Discard all non-selected streams at demuxer level so video packets are never buffered. */
        for (unsigned i = 0; i < f->fmt->nb_streams; i++) {
            if ((int)i != f->astream)
                f->fmt->streams[i]->discard = AVDISCARD_ALL;
        }
    }
    if (f->vstream < 0 && f->astream < 0) {
        snprintf(f->err, sizeof(f->err), "no video or audio stream");
        ffp_close(f);
        return AVERROR_STREAM_NOT_FOUND;
    }

    if (f->vstream >= 0) {
        AVStream* vst = f->fmt->streams[f->vstream];
        int use_hw = (hw && !codec_forces_sw(vst->codecpar->codec_id)) ? 1 : 0;
        ret = open_decoder(f, f->vstream, &f->vdec, use_hw);
        if (ret < 0) { ffp_close(f); return ret; }
    }

    if (f->astream >= 0) {
        ret = open_decoder(f, f->astream, &f->adec, 0);
        if (ret < 0) {
            /* audio is optional: keep playing video */
            f->adec = NULL;
            f->astream = -1;
        }
    }

    if (!f->vdec && !f->adec) {
        snprintf(f->err, sizeof(f->err), "no decodable video or audio stream");
        ffp_close(f);
        return AVERROR_DECODER_NOT_FOUND;
    }

    /* ---- info ---- */
    f->info.nb_video_streams = 0;
    f->info.nb_audio_streams = 0;
    for (unsigned i = 0; i < f->fmt->nb_streams; i++) {
        AVStream* st = f->fmt->streams[i];
        enum AVMediaType t = st->codecpar->codec_type;
        if (t == AVMEDIA_TYPE_VIDEO && !(st->disposition & AV_DISPOSITION_ATTACHED_PIC))
            f->info.nb_video_streams++;
        else if (t == AVMEDIA_TYPE_AUDIO)
            f->info.nb_audio_streams++;
    }

    f->info.duration_us = (f->fmt->duration > 0) ? f->fmt->duration : -1;
    if (f->info.duration_us <= 0) {
        int sidx = (f->vstream >= 0) ? f->vstream : f->astream;
        if (sidx >= 0) {
            AVStream* dst = f->fmt->streams[sidx];
            if (dst->duration != AV_NOPTS_VALUE && dst->duration > 0)
                f->info.duration_us = av_rescale_q(dst->duration, dst->time_base, AV_TIME_BASE_Q);
        }
    }
    f->info.start_time_us = (f->fmt->start_time != AV_NOPTS_VALUE) ? f->fmt->start_time : 0;
    if (f->vstream < 0 && f->astream >= 0) {
        AVStream* ast = f->fmt->streams[f->astream];
        if (f->fmt->start_time == AV_NOPTS_VALUE && ast->start_time != AV_NOPTS_VALUE)
            f->info.start_time_us = av_rescale_q(ast->start_time, ast->time_base, AV_TIME_BASE_Q);
    }

    if (f->vstream >= 0 && f->vdec) {
        AVStream* vst = f->fmt->streams[f->vstream];
        AVRational fr = av_guess_frame_rate(f->fmt, vst, NULL);
        f->info.width  = f->vdec->width;
        f->info.height = f->vdec->height;
        f->info.pix_fmt = vst->codecpar->format;

        const AVPixFmtDescriptor* desc = av_pix_fmt_desc_get(vst->codecpar->format);
        if (desc) {
            f->info.bit_depth = desc->comp[0].depth;
            f->info.has_alpha = (desc->flags & AV_PIX_FMT_FLAG_ALPHA) ? 1 : 0;
        } else {
            f->info.bit_depth = 8;
            f->info.has_alpha = 0;
        }

        fill_color(f, &f->info.color_space, &f->info.color_range,
                   &f->info.color_primaries, &f->info.color_trc, f->info.pix_fmt);
        if (f->info.color_space == AVCOL_SPC_UNSPECIFIED)
            f->info.color_space = vst->codecpar->color_space;
        if (f->info.color_range == AVCOL_RANGE_UNSPECIFIED)
            f->info.color_range = vst->codecpar->color_range;
        if (f->info.color_primaries == AVCOL_PRI_UNSPECIFIED)
            f->info.color_primaries = vst->codecpar->color_primaries;
        if (f->info.color_trc == AVCOL_TRC_UNSPECIFIED)
            f->info.color_trc = vst->codecpar->color_trc;

        f->info.is_hdr = (f->info.color_trc == AVCOL_TRC_SMPTE2084 ||
                          f->info.color_trc == AVCOL_TRC_ARIB_STD_B67) ? 1 : 0;
        f->info.interlaced = (vst->codecpar->field_order != AV_FIELD_PROGRESSIVE &&
                              vst->codecpar->field_order != AV_FIELD_UNKNOWN) ? 1 : 0;
        f->info.fps = (fr.den > 0) ? av_q2d(fr) : 0.0;
        f->info.frame_count = (vst->nb_frames > 0) ? (int64_t)vst->nb_frames : -1;
        av_strlcpy(f->info.codec, avcodec_get_name(vst->codecpar->codec_id), sizeof(f->info.codec));

        /* rotation */
        f->info.rotation = 0;
        {
            const AVPacketSideData* sd = NULL;
            int nb_sd = 0;
            const uint8_t* matrix = NULL;
#if LIBAVCODEC_VERSION_MAJOR >= 61
            sd = vst->codecpar->coded_side_data;
            nb_sd = vst->codecpar->nb_coded_side_data;
#else
            sd = vst->side_data;
            nb_sd = vst->nb_side_data;
#endif
            for (int i = 0; i < nb_sd; i++) {
                if (sd[i].type == AV_PKT_DATA_DISPLAYMATRIX && sd[i].size >= 9 * 4) {
                    matrix = sd[i].data;
                    break;
                }
            }
            if (matrix) {
                double rot = av_display_rotation_get((const int32_t*)matrix);
                if (rot == rot) { /* not NaN */
                    int deg = (int)(-rot);
                    deg = ((deg % 360) + 360) % 360;
                    deg = (deg / 90) * 90;
                    f->info.rotation = deg;
                }
            }
        }
    } else {
        /* audio-only: all video info fields stay zero */
        if (f->astream >= 0) {
            AVStream* ast = f->fmt->streams[f->astream];
            av_strlcpy(f->info.codec, avcodec_get_name(ast->codecpar->codec_id),
                       sizeof(f->info.codec));
        }
    }
    av_strlcpy(f->info.format, f->fmt->iformat->name ? f->fmt->iformat->name : "",
               sizeof(f->info.format));

    /* audio format: default 48 kHz stereo float */
    if (f->adec) {
        ret = setup_audio_swr(f);
        if (ret < 0) {
            swr_free(&f->swr);
            avcodec_free_context(&f->adec);
            f->adec = NULL;
            f->astream = -1;
            if (!f->vdec) {
                set_err(f, ret);
                ffp_close(f);
                return ret;
            }
        }
    }

    f->demux_eof = f->video_eof = f->audio_eof = 0;
    f->last_pts_us = 0;
    f->last_audio_pts_us = -1;
    f->last_audio_end_pts_us = -1;
    f->hw_failed = 0;
    f->video_skip_until_us = -1;
    f->video_skip_count = 0;
    f->audio_skip_until_us = -1;
    return 0;
}

int32_t ffp_open(void* h, const char* path, int32_t hw)
{
    return open_internal(h, path, hw, 0);
}

int32_t ffp_open_audio_only(void* h, const char* path)
{
    return open_internal(h, path, 0, 1);
}

void ffp_close(void* h)
{
    FFP* f = (FFP*)h;
    if (!f) return;
    if (f->vdec) avcodec_free_context(&f->vdec);
    if (f->adec) avcodec_free_context(&f->adec);
    if (f->fmt) avformat_close_input(&f->fmt);
    if (f->pending_vpkt) av_packet_free(&f->pending_vpkt);
    if (f->pending_apkt) av_packet_free(&f->pending_apkt);
    pktq_clear(&f->vq);
    pktq_clear(&f->aq);
    swr_free(&f->swr);
    av_channel_layout_uninit(&f->afmt_layout);
    memset(&f->afmt_layout, 0, sizeof(f->afmt_layout));
    sws_freeContext(f->sws_conv);
    f->sws_conv = NULL;
    sws_freeContext(f->sws_thumb);
    f->sws_thumb = NULL;
    f->in_fmt = -1;
    f->out_fmt = -1;
    if (f->oframe) av_frame_unref(f->oframe);
    if (f->sw_frame) av_frame_unref(f->sw_frame);
    subs_clear(f);
    av_freep(&f->path);
    f->sstream = -1;
    f->hw_active = 0;
    f->hw_failed = 0;
    f->video_skip_until_us = -1;
    f->video_skip_count = 0;
    f->audio_skip_until_us = -1;
    f->last_audio_pts_us = -1;
    f->last_audio_end_pts_us = -1;
    f->vstream = f->astream = -1;
    f->demux_eof = f->video_eof = f->audio_eof = 0;
}

int32_t ffp_get_info(void* h, FFPInfo* out)
{
    FFP* f = (FFP*)h;
    if (!f || !f->fmt || !out) return AVERROR(EINVAL);
    *out = f->info;
    return 0;
}

const char* ffp_last_error(void* h)
{
    FFP* f = (FFP*)h;
    return f ? f->err : "";
}

/* Read one packet from the demuxer and route it to the right queue.
 * Returns 1 if a packet was queued, 0 on demux EOF. */
static int demux_one(FFP* f)
{
    if (f->demux_eof || !f->fmt) return 0;
    for (;;) {
        int ret = av_read_frame(f->fmt, f->pkt);
        if (ret < 0) {
            if (ret != AVERROR(EAGAIN)) f->demux_eof = 1;
            return 0;
        }
        if (f->pkt->stream_index == f->vstream) {
            if (pktq_push(&f->vq, f->pkt) < 0) { av_packet_unref(f->pkt); return 0; }
            f->pkt = av_packet_alloc();
            return 1;
        }
        if (f->astream >= 0 && f->pkt->stream_index == f->astream) {
            if (pktq_push(&f->aq, f->pkt) < 0) { av_packet_unref(f->pkt); return 0; }
            f->pkt = av_packet_alloc();
            return 1;
        }
        av_packet_unref(f->pkt);
    }
}

static int64_t ts_to_us(FFP* f, AVStream* st, int64_t ts)
{
    if (ts == AV_NOPTS_VALUE) return AV_NOPTS_VALUE;
    return av_rescale_q(ts, st->time_base, AV_TIME_BASE_Q);
}

/* ------------------------------------------------------------------ */
/* layout classification + conversion to a renderer-friendly form      */
/* ------------------------------------------------------------------ */

typedef struct Layout {
    int layout;      /* 0 planar YUV/gray, 1 packed RGBA8, 2 gray, -1 needs conversion */
    int plane_count;
    int ss_w, ss_h;
    int depth;
    int has_alpha;
    int alpha_plane;
} Layout;

static void classify(enum AVPixelFormat fmt, Layout* L)
{
    memset(L, 0, sizeof(*L));
    L->alpha_plane = -1;
    L->ss_w = L->ss_h = 1;
    L->depth = 8;

    const AVPixFmtDescriptor* d = av_pix_fmt_desc_get(fmt);
    if (!d) { L->layout = -1; return; }
    if (d->comp[0].depth > 0) L->depth = d->comp[0].depth;

    if (d->flags & (AV_PIX_FMT_FLAG_HWACCEL | AV_PIX_FMT_FLAG_BAYER |
                    AV_PIX_FMT_FLAG_PAL | AV_PIX_FMT_FLAG_BITSTREAM |
                    AV_PIX_FMT_FLAG_BE | AV_PIX_FMT_FLAG_FLOAT |
                    AV_PIX_FMT_FLAG_XYZ)) {
        L->layout = -1;
        return;
    }
    /* Renderer expects 8..16-bit LSB-aligned little-endian samples. */
    if (L->depth > 16 || d->comp[0].shift != 0) {
        L->layout = -1;
        return;
    }

    if (d->flags & AV_PIX_FMT_FLAG_RGB) {
        if (fmt == AV_PIX_FMT_RGBA) {
            L->layout = 1;
            L->plane_count = 1;
            L->has_alpha = 1;
            L->alpha_plane = 0;
        } else {
            L->layout = -1;
        }
        return;
    }

    if (d->nb_components >= 3) {
        /* semi-planar (NV12/P010): chroma components interleaved in plane 1 */
        if (d->comp[0].plane == 0 &&
            d->comp[1].plane == 1 && d->comp[2].plane == 1 &&
            d->comp[1].step == 2 && d->comp[2].step == 2 &&
            d->comp[1].offset == 0 && d->comp[2].offset == 1) {
            L->ss_w = 1 << d->log2_chroma_w;
            L->ss_h = 1 << d->log2_chroma_h;
            L->plane_count = 2;
            L->layout = 3;
            return;
        }
        if (d->comp[0].plane != 0 || d->comp[1].plane != 1 || d->comp[2].plane != 2) {
            L->layout = -1;
            return;
        }
        L->ss_w = 1 << d->log2_chroma_w;
        L->ss_h = 1 << d->log2_chroma_h;
        L->plane_count = 3;
        if (d->nb_components == 4 && d->comp[3].plane == 3) {
            L->plane_count = 4;
            L->has_alpha = 1;
            L->alpha_plane = 3;
        }
        L->layout = 0;
        return;
    }

    if (d->nb_components == 1) { L->layout = 2; L->plane_count = 1; return; }
    L->layout = -1;
}

static void fill_frame(AVFrame* fr, const Layout* L, FFPFrame* out)
{
    out->width = fr->width;
    out->height = fr->height;
    out->pix_fmt = fr->format;
    out->key_frame = (fr->flags & AV_FRAME_FLAG_KEY) ? 1 : 0;
    out->layout = L->layout;
    out->plane_count = L->plane_count;
    out->subsample_w = L->ss_w;
    out->subsample_h = L->ss_h;
    out->depth = L->depth;
    out->has_alpha = L->has_alpha;
    out->alpha_plane = L->alpha_plane;
    for (int i = 0; i < 4; i++) {
        out->data[i] = fr->data[i];
        out->linesize[i] = fr->linesize[i];
    }
}

static enum AVPixelFormat pick_target(const AVPixFmtDescriptor* d, int depth, int alpha)
{
    /* Convert RGB, planar GBR, Bayer, XYZ12, and float formats to RGBA8 to preserve 4:4:4 chroma and alpha. */
    if (d && (d->flags & (AV_PIX_FMT_FLAG_RGB | AV_PIX_FMT_FLAG_BAYER |
                          AV_PIX_FMT_FLAG_XYZ | AV_PIX_FMT_FLAG_FLOAT)))
        return AV_PIX_FMT_RGBA;
    if (alpha) return (depth > 8) ? AV_PIX_FMT_YUVA444P10LE : AV_PIX_FMT_YUVA444P;
    int ssw = d ? d->log2_chroma_w : 1;
    int ssh = d ? d->log2_chroma_h : 1;
    if (depth > 8) {
        if (ssw == 0) return AV_PIX_FMT_YUV444P10LE;
        if (ssh == 0) return AV_PIX_FMT_YUV422P10LE;
        return AV_PIX_FMT_YUV420P10LE;
    }
    if (ssw == 0) return AV_PIX_FMT_YUV444P;
    if (ssh == 0) return AV_PIX_FMT_YUV422P;
    return AV_PIX_FMT_YUV420P;
}

static int convert_frame(FFP* f, AVFrame* src, Layout* L)
{
    const AVPixFmtDescriptor* d = av_pix_fmt_desc_get((enum AVPixelFormat)src->format);
    int depth = (d && d->comp[0].depth) ? d->comp[0].depth : 8;
    int alpha = (d && (d->flags & AV_PIX_FMT_FLAG_ALPHA)) ? 1 : 0;
    enum AVPixelFormat target = pick_target(d, depth, alpha);

    int need_setup = (f->in_fmt != src->format || f->out_fmt != target ||
                      !f->sws_conv || !f->oframe->data[0] ||
                      f->oframe->width != src->width || f->oframe->height != src->height);

    if (need_setup) {
        sws_freeContext(f->sws_conv);
        f->sws_conv = sws_getContext(src->width, src->height, (enum AVPixelFormat)src->format,
                                     src->width, src->height, target,
                                     SWS_BILINEAR, NULL, NULL, NULL);
        if (!f->sws_conv && d && (d->flags & AV_PIX_FMT_FLAG_BAYER)) {
            /* Some swscale builds only accept SWS_FAST_BILINEAR for Bayer demosaic. */
            f->sws_conv = sws_getContext(src->width, src->height, (enum AVPixelFormat)src->format,
                                         src->width, src->height, target,
                                         SWS_FAST_BILINEAR, NULL, NULL, NULL);
        }
        if (!f->sws_conv) {
            f->in_fmt = -1;
            f->out_fmt = -1;
            snprintf(f->err, sizeof(f->err), "swscale does not support %s -> %s",
                     av_get_pix_fmt_name((enum AVPixelFormat)src->format),
                     av_get_pix_fmt_name(target));
            return AVERROR(ENOSYS);
        }
        f->in_fmt = src->format;
        f->out_fmt = target;

        av_frame_unref(f->oframe);
        f->oframe->format = target;
        f->oframe->width = src->width;
        f->oframe->height = src->height;
        if (av_frame_get_buffer(f->oframe, 32) < 0) {
            sws_freeContext(f->sws_conv);
            f->sws_conv = NULL;
            f->in_fmt = -1;
            f->out_fmt = -1;
            return AVERROR(ENOMEM);
        }
    }

    if (av_frame_make_writable(f->oframe) < 0) return AVERROR(ENOMEM);
    int scaled = sws_scale(f->sws_conv, (const uint8_t* const*)src->data, src->linesize,
                           0, src->height, f->oframe->data, f->oframe->linesize);
    if (scaled <= 0) {
        snprintf(f->err, sizeof(f->err), "sws_scale failed for %s -> %s",
                 av_get_pix_fmt_name((enum AVPixelFormat)src->format),
                 av_get_pix_fmt_name(target));
        return AVERROR_INVALIDDATA;
    }

    f->oframe->pts = src->pts;
    f->oframe->best_effort_timestamp = src->best_effort_timestamp;
    f->oframe->duration = src->duration;
    f->oframe->flags = src->flags;
    f->oframe->colorspace = src->colorspace;
    f->oframe->color_range = src->color_range;
    f->oframe->color_primaries = src->color_primaries;
    f->oframe->color_trc = src->color_trc;

    classify(target, L);
    /* Preserve opaque semantics when converting non-alpha RAW/RGB/Bayer/XYZ/EXR frames into RGBA8. */
    if (L->layout == 1 && !alpha) {
        L->has_alpha = 0;
        L->alpha_plane = -1;
    }
    return 0;
}

static int fallback_to_sw_video(FFP* f)
{
    if (!f || f->hw_failed || f->vstream < 0) return AVERROR(EINVAL);
    f->hw_failed = 1;

    AVCodecContext* sw = NULL;
    int ret = open_decoder(f, f->vstream, &sw, 0);
    if (ret < 0) return ret;

    int64_t resume_us = f->last_pts_us >= 0 ? f->last_pts_us : 0;
    if (f->vdec) avcodec_free_context(&f->vdec);
    f->vdec = sw;
    f->hw_active = 0;
    f->info.hw = 0;

    if (ffp_seek_us(f, resume_us) >= 0 && resume_us > 0) {
        f->video_skip_until_us = resume_us;
        f->video_skip_count = 0;
        f->audio_skip_until_us = resume_us;
    }
    return 0;
}

int32_t ffp_next_frame(void* h, FFPFrame* out)
{
    FFP* f = (FFP*)h;
    if (!f || !out) return AVERROR(EINVAL);
    if (!f->vdec) return 0;   /* audio-only / no video decoder */

    int demux_steps = 0;
    int eagain_spins = 0;

    for (;;) {
        int ret = avcodec_receive_frame(f->vdec, f->vframe);
        if (ret == 0) {
            eagain_spins = 0;
            AVStream* vst = f->fmt->streams[f->vstream];
            AVFrame* src = f->vframe;

            if (src->format == AV_PIX_FMT_D3D11) {
                av_frame_unref(f->sw_frame);
                int tr = av_hwframe_transfer_data(f->sw_frame, src, 0);
                if (tr < 0) {
                    if (!f->hw_failed && fallback_to_sw_video(f) == 0)
                        continue;
                    set_err(f, tr);
                    return tr;
                }
                f->hw_active = 1;
                f->sw_frame->pts = src->pts;
                f->sw_frame->duration = src->duration;
                if (f->sw_frame->best_effort_timestamp == AV_NOPTS_VALUE)
                    f->sw_frame->best_effort_timestamp = src->best_effort_timestamp;
                src = f->sw_frame;
            }

            int64_t ts = src->best_effort_timestamp;
            if (ts == AV_NOPTS_VALUE) ts = src->pts;
            int64_t pts_us = ts_to_us(f, vst, ts);
            if (pts_us == AV_NOPTS_VALUE) pts_us = f->last_pts_us;
            f->last_pts_us = pts_us;

            if (f->video_skip_until_us >= 0) {
                if (pts_us < f->video_skip_until_us - 1000 && f->video_skip_count++ < 600)
                    continue;
                f->video_skip_until_us = -1;
                f->video_skip_count = 0;
            }

            Layout L;
            classify((enum AVPixelFormat)src->format, &L);
            if (L.layout < 0) {
                int cret = convert_frame(f, src, &L);
                if (cret < 0) return cret;
                src = f->oframe;
            }

            memset(out, 0, sizeof(*out));
            fill_frame(src, &L, out);
            out->hw = f->hw_active;
            f->info.hw = f->hw_active;
            out->pts_us = pts_us;

            int64_t dur = src->duration;
            if (dur > 0) out->duration_us = ts_to_us(f, vst, dur);
            else if (f->info.fps > 0.0) out->duration_us = (int64_t)(1000000.0 / f->info.fps);
            else out->duration_us = 0;

            out->color_space = src->colorspace;
            out->color_range = src->color_range;
            out->color_primaries = src->color_primaries;
            out->color_trc = src->color_trc;
            if (out->color_space == AVCOL_SPC_UNSPECIFIED) out->color_space = f->info.color_space;
            if (out->color_range == AVCOL_RANGE_UNSPECIFIED) out->color_range = f->info.color_range;
            if (out->color_primaries == AVCOL_PRI_UNSPECIFIED) out->color_primaries = f->info.color_primaries;
            if (out->color_trc == AVCOL_TRC_UNSPECIFIED) out->color_trc = f->info.color_trc;

            f->info.pix_fmt = src->format;
            f->info.bit_depth = L.depth;
            f->info.has_alpha = L.has_alpha;
            f->has_frame = 1;
            return 1;
        }
        if (ret == AVERROR_EOF) return 0;
        if (ret != AVERROR(EAGAIN)) { set_err(f, ret); return ret; }

        AVPacket* p = f->pending_vpkt;
        if (p) {
            f->pending_vpkt = NULL;
        } else {
            p = pktq_pop(&f->vq);
        }
        if (!p) {
            if (f->demux_eof) {
                /* no more packets: flush the decoder */
                avcodec_send_packet(f->vdec, NULL);
                continue;
            }
            if (demux_steps++ >= 512) return AVERROR(EAGAIN);
            if (!demux_one(f)) {
                if (f->demux_eof) {
                    avcodec_send_packet(f->vdec, NULL);
                    continue;
                }
                return AVERROR(EAGAIN);
            }
            continue;
        }
        ret = avcodec_send_packet(f->vdec, p);
        if (ret == AVERROR(EAGAIN)) {
            f->pending_vpkt = p;
            if (++eagain_spins > 16) return AVERROR(EAGAIN);
            continue;
        }
        eagain_spins = 0;
        av_packet_free(&p);
        if (ret < 0 && ret != AVERROR_EOF) {
            set_err(f, ret);
            return ret;
        }
    }
}

int32_t ffp_seek_us(void* h, int64_t us)
{
    FFP* f = (FFP*)h;
    if (!f || !f->fmt) return AVERROR(EINVAL);
    int sidx = (f->vstream >= 0) ? f->vstream : f->astream;
    if (sidx < 0) return AVERROR(EINVAL);

    AVStream* st = f->fmt->streams[sidx];
    int64_t ts = av_rescale_q(us, AV_TIME_BASE_Q, st->time_base);
    int ret = av_seek_frame(f->fmt, sidx, ts, AVSEEK_FLAG_BACKWARD);
    if (ret < 0) {
        ret = avformat_seek_file(f->fmt, -1, INT64_MIN, us, INT64_MAX, 0);
    }
    if (ret < 0) { set_err(f, ret); return ret; }

    if (f->vdec) avcodec_flush_buffers(f->vdec);
    if (f->adec) avcodec_flush_buffers(f->adec);
    if (f->swr) {
        swr_close(f->swr);
        swr_init(f->swr);
    }
    if (f->pending_vpkt) av_packet_free(&f->pending_vpkt);
    if (f->pending_apkt) av_packet_free(&f->pending_apkt);
    pktq_clear(&f->vq);
    pktq_clear(&f->aq);
    f->demux_eof = f->video_eof = f->audio_eof = 0;
    f->video_skip_until_us = -1;
    f->video_skip_count = 0;
    f->audio_skip_until_us = (us > 0) ? us : -1;
    f->last_pts_us = us;
    f->last_audio_pts_us = -1;
    f->last_audio_end_pts_us = -1;
    return 0;
}

int32_t ffp_set_audio_output(void* h, int32_t sample_rate, int32_t channels)
{
    FFP* f = (FFP*)h;
    if (!f || !f->adec) return 0;
    if (sample_rate <= 0) sample_rate = 48000;
    if (channels <= 0 || channels > 8) channels = 2;
    if (f->swr && f->afmt.sample_rate == sample_rate && f->afmt.channels == channels)
        return 0;

    swr_free(&f->swr);
    av_channel_layout_uninit(&f->afmt_layout);
    if (channels == 6) {
        /* Maps 6 channels to 5.1 (FL,FR,FC,LFE,surround L/R) matching Windows KSAUDIO_SPEAKER_5POINT1. */
        AVChannelLayout layout = AV_CHANNEL_LAYOUT_5POINT1;
        av_channel_layout_copy(&f->afmt_layout, &layout);
    } else if (channels == 8) {
        /* Maps 8 channels to 7.1 (FL,FR,FC,LFE,BL,BR,SL,SR) matching Windows KSAUDIO_SPEAKER_7POINT1. */
        AVChannelLayout layout = AV_CHANNEL_LAYOUT_7POINT1;
        av_channel_layout_copy(&f->afmt_layout, &layout);
    } else {
        av_channel_layout_default(&f->afmt_layout, channels);
    }

    int ret = swr_alloc_set_opts2(&f->swr,
                                  &f->afmt_layout, AV_SAMPLE_FMT_FLT, sample_rate,
                                  &f->adec->ch_layout, f->adec->sample_fmt, f->adec->sample_rate,
                                  0, NULL);
    if (ret < 0) return ret;
    if (swr_init(f->swr) < 0) { swr_free(&f->swr); return AVERROR(EINVAL); }

    f->afmt.sample_rate = sample_rate;
    f->afmt.channels = channels;
    f->afmt.is_float = 1;
    return 0;
}

int32_t ffp_has_video(void* h)
{
    FFP* f = (FFP*)h;
    return (f && f->vstream >= 0) ? 1 : 0;
}

int32_t ffp_stream_count(void* h)
{
    FFP* f = (FFP*)h;
    if (!f || !f->fmt) return 0;
    int32_t n = 0;
    for (unsigned i = 0; i < f->fmt->nb_streams; i++) {
        enum AVMediaType t = f->fmt->streams[i]->codecpar->codec_type;
        if (t == AVMEDIA_TYPE_AUDIO || t == AVMEDIA_TYPE_SUBTITLE) n++;
    }
    return n;
}

int32_t ffp_get_stream_info(void* h, int32_t n, FFPStreamInfo* out)
{
    FFP* f = (FFP*)h;
    if (!f || !f->fmt || !out || n < 0) return AVERROR(EINVAL);
    int32_t k = 0;
    for (unsigned i = 0; i < f->fmt->nb_streams; i++) {
        AVStream* st = f->fmt->streams[i];
        AVCodecParameters* par = st->codecpar;
        int32_t type;
        if (par->codec_type == AVMEDIA_TYPE_AUDIO) type = 1;
        else if (par->codec_type == AVMEDIA_TYPE_SUBTITLE) type = 2;
        else continue;
        if (k++ != n) continue;

        memset(out, 0, sizeof(*out));
        out->index = (int32_t)i;
        out->type = type;
        if (type == 1) {
            out->channels = par->ch_layout.nb_channels > 0 ? par->ch_layout.nb_channels : 0;
            out->sample_rate = par->sample_rate > 0 ? par->sample_rate : 0;
            int bits = par->bits_per_raw_sample > 0 ? par->bits_per_raw_sample
                                                    : par->bits_per_coded_sample;
            out->bits = bits > 0 ? bits : 0;
        }
        out->is_default = (st->disposition & AV_DISPOSITION_DEFAULT) ? 1 : 0;
        av_strlcpy(out->codec, avcodec_get_name(par->codec_id), sizeof(out->codec));
        const AVDictionaryEntry* e = av_dict_get(st->metadata, "language", NULL, 0);
        if (e && e->value) av_strlcpy(out->language, e->value, sizeof(out->language));
        e = av_dict_get(st->metadata, "title", NULL, 0);
        if (e && e->value) av_strlcpy(out->title, e->value, sizeof(out->title));
        return 0;
    }
    return AVERROR(EINVAL);
}

int32_t ffp_select_audio(void* h, int32_t stream_index)
{
    FFP* f = (FFP*)h;
    if (!f || !f->fmt || stream_index < 0 ||
        (unsigned)stream_index >= f->fmt->nb_streams)
        return AVERROR(EINVAL);
    AVStream* st = f->fmt->streams[stream_index];
    if (st->codecpar->codec_type != AVMEDIA_TYPE_AUDIO) return AVERROR(EINVAL);

    if (f->adec) avcodec_free_context(&f->adec);
    swr_free(&f->swr);
    av_channel_layout_uninit(&f->afmt_layout);
    memset(&f->afmt_layout, 0, sizeof(f->afmt_layout));
    memset(&f->afmt, 0, sizeof(f->afmt));
    if (f->pending_apkt) av_packet_free(&f->pending_apkt);
    pktq_clear(&f->aq);
    f->audio_eof = 0;
    f->audio_skip_until_us = -1;
    f->last_audio_pts_us = -1;
    f->last_audio_end_pts_us = -1;
    f->astream = -1;

    AVCodecContext* ndec = NULL;
    int ret = open_decoder(f, stream_index, &ndec, 0);
    if (ret < 0) return ret;
    f->adec = ndec;
    f->astream = stream_index;

    ret = setup_audio_swr(f);
    if (ret < 0) {
        avcodec_free_context(&f->adec);
        f->astream = -1;
        set_err(f, ret);
        return ret;
    }
    return 0;
}

int64_t ffp_last_audio_pts_us(void* h)
{
    FFP* f = (FFP*)h;
    return f ? f->last_audio_pts_us : -1;
}

int32_t ffp_read_audio(void* h, FFPAudioFormat* fmt, float* out, int32_t max_frames)
{
    FFP* f = (FFP*)h;
    if (!f) return AVERROR(EINVAL);
    if (!f->adec || !f->swr) return 0;
    if (fmt) *fmt = f->afmt;

    int demux_steps = 0;
    int eagain_spins = 0;

    for (;;) {
        int ret = avcodec_receive_frame(f->adec, f->aframe);
        if (ret == 0) {
            eagain_spins = 0;
            int64_t frame_pts_us = AV_NOPTS_VALUE;
            if (f->astream >= 0) {
                AVStream* ast = f->fmt->streams[f->astream];
                int64_t ts = f->aframe->best_effort_timestamp;
                if (ts == AV_NOPTS_VALUE) ts = f->aframe->pts;
                frame_pts_us = ts_to_us(f, ast, ts);
            }
            if (f->audio_skip_until_us >= 0 && frame_pts_us != AV_NOPTS_VALUE) {
                if (frame_pts_us < f->audio_skip_until_us - 1000) continue;
                f->audio_skip_until_us = -1;
            }
            int64_t delay_samples = (f->afmt.sample_rate > 0)
                ? swr_get_delay(f->swr, f->afmt.sample_rate)
                : 0;
            uint8_t* dst[1] = { (uint8_t*)out };
            int got = swr_convert(f->swr, dst, max_frames,
                                  (const uint8_t**)f->aframe->extended_data,
                                  f->aframe->nb_samples);
            if (got < 0) { set_err(f, got); return got; }
            if (got == 0) continue; /* resampler buffering delay, not EOF */
            if (frame_pts_us != AV_NOPTS_VALUE && f->afmt.sample_rate > 0) {
                AVRational sr_q = { 1, f->afmt.sample_rate };
                int64_t delay_us = (delay_samples > 0)
                    ? av_rescale_q(delay_samples, sr_q, AV_TIME_BASE_Q)
                    : 0;
                int64_t out_pts_us = frame_pts_us - delay_us;
                if (out_pts_us == -1) out_pts_us = 0;
                f->last_audio_pts_us = out_pts_us;
                int64_t dur_us = av_rescale_q(got, sr_q, AV_TIME_BASE_Q);
                int64_t end_pts_us = out_pts_us + dur_us;
                if (end_pts_us == -1) end_pts_us = 0;
                f->last_audio_end_pts_us = end_pts_us;
            } else {
                f->last_audio_pts_us = -1;
                f->last_audio_end_pts_us = -1;
            }
            return got;
        }
        if (ret == AVERROR_EOF) {
            uint8_t* dst[1] = { (uint8_t*)out };
            int got = swr_convert(f->swr, dst, max_frames, NULL, 0);
            if (got > 0) {
                if (f->last_audio_end_pts_us != -1 && f->afmt.sample_rate > 0) {
                    AVRational sr_q = { 1, f->afmt.sample_rate };
                    f->last_audio_pts_us = f->last_audio_end_pts_us;
                    int64_t dur_us = av_rescale_q(got, sr_q, AV_TIME_BASE_Q);
                    int64_t end_pts_us = f->last_audio_end_pts_us + dur_us;
                    if (end_pts_us == -1) end_pts_us = 0;
                    f->last_audio_end_pts_us = end_pts_us;
                } else {
                    f->last_audio_pts_us = -1;
                }
                return got;
            }
            return 0;
        }
        if (ret != AVERROR(EAGAIN)) { set_err(f, ret); return ret; }

        AVPacket* p = f->pending_apkt;
        if (p) {
            f->pending_apkt = NULL;
        } else {
            p = pktq_pop(&f->aq);
        }
        if (!p) {
            if (f->demux_eof) { avcodec_send_packet(f->adec, NULL); continue; }
            if (demux_steps++ >= 128) return AVERROR(EAGAIN);
            if (!demux_one(f)) {
                if (f->demux_eof) { avcodec_send_packet(f->adec, NULL); continue; }
                return AVERROR(EAGAIN);
            }
            continue;
        }
        ret = avcodec_send_packet(f->adec, p);
        if (ret == AVERROR(EAGAIN)) {
            f->pending_apkt = p;
            if (++eagain_spins > 16) return AVERROR(EAGAIN);
            continue;
        }
        eagain_spins = 0;
        av_packet_free(&p);
        if (ret < 0 && ret != AVERROR_EOF) {
            set_err(f, ret);
            return ret;
        }
    }
}

/* ------------------------------------------------------------------ */
/* subtitles: parsed into memory from a temporary format context       */
/* ------------------------------------------------------------------ */

typedef struct SubList {
    SubEvent* items;
    int32_t   count;
    int32_t   cap;
} SubList;

static void sublist_free(SubList* l)
{
    if (!l) return;
    for (int32_t i = 0; i < l->count; i++) free(l->items[i].text);
    free(l->items);
    l->items = NULL;
    l->count = l->cap = 0;
}

static int sublist_push(SubList* l, int64_t start_us, int64_t end_us, char* text)
{
    if (l->count == l->cap) {
        int32_t ncap = l->cap ? l->cap * 2 : 64;
        SubEvent* n = (SubEvent*)realloc(l->items, (size_t)ncap * sizeof(SubEvent));
        if (!n) { free(text); return AVERROR(ENOMEM); }
        l->items = n;
        l->cap = ncap;
    }
    l->items[l->count].start_us = start_us;
    l->items[l->count].end_us = end_us;
    l->items[l->count].text = text;
    l->count++;
    return 0;
}

static int is_sub_ws(unsigned char c)
{
    return c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\f' || c == '\v';
}

static char* finish_text(char* buf)
{
    if (!buf) return NULL;
    char* start = buf;
    while (*start && is_sub_ws((unsigned char)*start)) start++;
    size_t n = strlen(start);
    while (n > 0 && is_sub_ws((unsigned char)start[n - 1])) start[--n] = 0;
    if (n == 0) { free(buf); return NULL; }
    memmove(buf, start, n + 1);
    return buf;
}

static char* normalize_plain(const char* s)
{
    if (!s) return NULL;
    size_t len = strlen(s);
    char* out = (char*)malloc(len + 1);
    if (!out) return NULL;
    char* w = out;
    for (const char* p = s; *p; ) {
        if (*p == '\r') {
            if (p[1] == '\n') p++;
            *w++ = '\n'; p++;
        } else if (*p == '\\' && (p[1] == 'N' || p[1] == 'n')) {
            *w++ = '\n'; p += 2;
        } else if (*p == '\\' && p[1] == 'h') {
            *w++ = ' '; p += 2;
        } else {
            *w++ = *p++;
        }
    }
    *w = 0;
    return finish_text(out);
}

static char* normalize_ass(const char* s)
{
    if (!s) return NULL;
    size_t len = strlen(s);
    char* out = (char*)malloc(len + 1);
    if (!out) return NULL;
    char* w = out;
    for (const char* p = s; *p; ) {
        if (*p == '{') {
            const char* close = strchr(p + 1, '}');
            if (close) { p = close + 1; continue; }
        }
        if (*p == '\\' && (p[1] == 'N' || p[1] == 'n')) {
            *w++ = '\n'; p += 2; continue;
        }
        if (*p == '\\' && p[1] == 'h') {
            *w++ = ' '; p += 2; continue;
        }
        if (*p == '\r') {
            if (p[1] == '\n') p++;
            *w++ = '\n'; p++; continue;
        }
        *w++ = *p++;
    }
    *w = 0;
    return finish_text(out);
}

/* FFmpeg's ASS rects are "ReadOrder,Layer,Style,Name,MarginL,MarginR,MarginV,Effect,Text":
 * skip the 8 leading comma-separated fields, then clean ASS overrides. */
static char* extract_ass_text(const char* ass)
{
    if (!ass) return NULL;
    const char* p = ass;
    for (int i = 0; i < 8; i++) {
        const char* c = strchr(p, ',');
        if (!c) return NULL;
        p = c + 1;
    }
    return normalize_ass(p);
}

static int str_append(char** buf, size_t* len, size_t* cap, const char* s)
{
    size_t sl = strlen(s);
    if (*len + sl + 1 > *cap) {
        size_t ncap = *cap ? *cap * 2 : 128;
        while (ncap < *len + sl + 1) ncap *= 2;
        char* n = (char*)realloc(*buf, ncap);
        if (!n) return AVERROR(ENOMEM);
        *buf = n;
        *cap = ncap;
    }
    memcpy(*buf + *len, s, sl + 1);
    *len += sl;
    return 0;
}

static int sub_event_cmp(const void* a, const void* b)
{
    const SubEvent* x = (const SubEvent*)a;
    const SubEvent* y = (const SubEvent*)b;
    if (x->start_us < y->start_us) return -1;
    if (x->start_us > y->start_us) return 1;
    return 0;
}

static int parse_subtitles(FFP* f, int stream_index, SubList* out)
{
    if (!f->path) return AVERROR(EINVAL);

    AVFormatContext* tf = NULL;
    int ret = avformat_open_input(&tf, f->path, NULL, NULL);
    if (ret < 0) return ret;
    ret = avformat_find_stream_info(tf, NULL);
    if (ret < 0) { avformat_close_input(&tf); return ret; }
    if ((unsigned)stream_index >= tf->nb_streams) {
        avformat_close_input(&tf);
        return AVERROR(EINVAL);
    }

    AVStream* st = tf->streams[stream_index];
    if (st->codecpar->codec_type != AVMEDIA_TYPE_SUBTITLE) {
        avformat_close_input(&tf);
        return AVERROR(EINVAL);
    }

    const AVCodec* dec = avcodec_find_decoder(st->codecpar->codec_id);
    if (!dec) {
        avformat_close_input(&tf);
        return AVERROR_DECODER_NOT_FOUND;
    }
    AVCodecContext* ctx = avcodec_alloc_context3(dec);
    if (!ctx) { avformat_close_input(&tf); return AVERROR(ENOMEM); }
    ret = avcodec_parameters_to_context(ctx, st->codecpar);
    if (ret < 0) {
        avcodec_free_context(&ctx);
        avformat_close_input(&tf);
        return ret;
    }
    ctx->pkt_timebase = st->time_base;
    if (st->codecpar->codec_id == AV_CODEC_ID_SVG && ctx->priv_data) {
        av_opt_set_int(ctx->priv_data, "width", 2048, 0);
        av_opt_set_int(ctx->priv_data, "keep_ar", 1, 0);
    }

    ret = avcodec_open2(ctx, dec, NULL);
    if (ret < 0) {
        avcodec_free_context(&ctx);
        avformat_close_input(&tf);
        return ret;
    }

    AVPacket* pkt = av_packet_alloc();
    if (!pkt) {
        avcodec_free_context(&ctx);
        avformat_close_input(&tf);
        return AVERROR(ENOMEM);
    }

    while ((ret = av_read_frame(tf, pkt)) >= 0) {
        if (pkt->stream_index != stream_index) {
            av_packet_unref(pkt);
            continue;
        }

        int64_t pts = pkt->pts != AV_NOPTS_VALUE ? pkt->pts : pkt->dts;
        int64_t pkt_start_us = (pts != AV_NOPTS_VALUE)
                             ? av_rescale_q(pts, st->time_base, AV_TIME_BASE_Q)
                             : AV_NOPTS_VALUE;
        int64_t pkt_dur_us = (pkt->duration > 0)
                           ? av_rescale_q(pkt->duration, st->time_base, AV_TIME_BASE_Q)
                           : 0;

        AVSubtitle sub;
        memset(&sub, 0, sizeof(sub));
        int got = 0;
        int dret = avcodec_decode_subtitle2(ctx, &sub, &got, pkt);
        if (dret < 0) {
            av_packet_unref(pkt);
            continue;
        }
        if (got) {
            char* combined = NULL;
            size_t clen = 0, ccap = 0;
            for (unsigned r = 0; r < sub.num_rects; r++) {
                AVSubtitleRect* rect = sub.rects[r];
                if (!rect) continue;
                char* piece = NULL;
                if (rect->type == SUBTITLE_ASS) {
                    piece = extract_ass_text(rect->ass);
                    if (!piece && rect->text) piece = normalize_plain(rect->text);
                } else if (rect->type == SUBTITLE_TEXT) {
                    piece = normalize_plain(rect->text);
                }
                if (!piece) continue;
                if (combined && clen > 0) {
                    if (str_append(&combined, &clen, &ccap, "\n") < 0) {
                        free(piece);
                        break;
                    }
                }
                if (str_append(&combined, &clen, &ccap, piece) < 0) {
                    free(piece);
                    break;
                }
                free(piece);
            }

            if (combined && combined[0]) {
                int64_t base = pkt_start_us;
                if (base == AV_NOPTS_VALUE)
                    base = (sub.pts != AV_NOPTS_VALUE) ? sub.pts : 0;
                int64_t start_us = base + (int64_t)sub.start_display_time * 1000;
                int64_t end_us = base + (int64_t)sub.end_display_time * 1000;
                if (end_us <= start_us && pkt_dur_us > 0) {
                    end_us = start_us + pkt_dur_us;
                    if (end_us <= start_us) end_us = start_us + 1;
                }
                int pr = sublist_push(out, start_us, end_us, combined);
                if (pr < 0) {
                    avsubtitle_free(&sub);
                    av_packet_unref(pkt);
                    av_packet_free(&pkt);
                    avcodec_free_context(&ctx);
                    avformat_close_input(&tf);
                    return pr;
                }
            } else {
                free(combined);
            }
            avsubtitle_free(&sub);
        }
        av_packet_unref(pkt);
    }

    av_packet_free(&pkt);
    avcodec_free_context(&ctx);
    avformat_close_input(&tf);

    if (out->count > 1)
        qsort(out->items, (size_t)out->count, sizeof(SubEvent), sub_event_cmp);

    for (int32_t i = 0; i < out->count; i++) {
        if (out->items[i].end_us <= out->items[i].start_us) {
            int64_t fallback = out->items[i].start_us + 3000000;
            if (i + 1 < out->count && out->items[i + 1].start_us > out->items[i].start_us)
                fallback = out->items[i + 1].start_us;
            out->items[i].end_us = fallback;
        }
    }
    return 0;
}

int32_t ffp_select_subtitle(void* h, int32_t stream_index)
{
    FFP* f = (FFP*)h;
    if (!f || !f->fmt) return AVERROR(EINVAL);

    subs_clear(f);
    f->sstream = -1;
    if (stream_index == -1) return 0;

    if (stream_index < 0 || (unsigned)stream_index >= f->fmt->nb_streams)
        return AVERROR(EINVAL);
    AVStream* st = f->fmt->streams[stream_index];
    if (st->codecpar->codec_type != AVMEDIA_TYPE_SUBTITLE) return AVERROR(EINVAL);

    switch (st->codecpar->codec_id) {
    case AV_CODEC_ID_DVD_SUBTITLE:
    case AV_CODEC_ID_DVB_SUBTITLE:
    case AV_CODEC_ID_HDMV_PGS_SUBTITLE:
    case AV_CODEC_ID_XSUB:
    case AV_CODEC_ID_DVB_TELETEXT:
    case AV_CODEC_ID_ARIB_CAPTION:
        snprintf(f->err, sizeof(f->err), "bitmap subtitle codec %s is not supported",
                 avcodec_get_name(st->codecpar->codec_id));
        return AVERROR(ENOSYS);
    default:
        break;
    }

    SubList list;
    memset(&list, 0, sizeof(list));
    int ret = parse_subtitles(f, stream_index, &list);
    if (ret < 0) {
        sublist_free(&list);
        set_err(f, ret);
        return ret;
    }

    f->subs = list.items;
    f->sub_count = list.count;
    f->sstream = stream_index;
    return 0;
}

int32_t ffp_subtitle_count(void* h)
{
    FFP* f = (FFP*)h;
    return f ? f->sub_count : 0;
}

int32_t ffp_subtitle_event(void* h, int32_t n, int64_t* start_us, int64_t* end_us,
                           char* out, int32_t out_size)
{
    FFP* f = (FFP*)h;
    if (!f || !out || out_size <= 0 || n < 0 || n >= f->sub_count) return 0;
    const SubEvent* ev = &f->subs[n];
    if (start_us) *start_us = ev->start_us;
    if (end_us) *end_us = ev->end_us;

    const char* t = ev->text ? ev->text : "";
    size_t len = strlen(t);
    size_t maxcopy = (size_t)out_size - 1;
    int complete = (len <= maxcopy);
    if (len > maxcopy) {
        len = maxcopy;
        /* do not cut a UTF-8 sequence in half */
        while (len > 0 && ((unsigned char)t[len] & 0xC0) == 0x80) len--;
    }
    if (len) memcpy(out, t, len);
    out[len] = 0;
    return complete ? 1 : 0;
}

int32_t ffp_grab_bgra(void* h, int64_t us, int32_t out_w, int32_t out_h, uint8_t* out)
{
    FFP* f = (FFP*)h;
    if (!f || !f->vdec || !out || out_w <= 0 || out_h <= 0) return AVERROR(EINVAL);

    if (us > 0 || f->has_frame) {
        int ret = ffp_seek_us(h, us);
        if (ret < 0) return ret;
    }

    FFPFrame fr;
    memset(&fr, 0, sizeof(fr));
    int ok = 0;
    for (int i = 0; i < 400; i++) {
        int r = ffp_next_frame(h, &fr);
        if (r == AVERROR(EAGAIN)) continue;
        if (r == 0) return AVERROR_EOF;
        if (r < 0) return r;
        if (fr.pts_us >= us) { ok = 1; break; }
    }
    if (!ok) return AVERROR(EAGAIN);
    if (fr.width <= 0 || fr.height <= 0 || !fr.data[0]) return AVERROR_INVALIDDATA;

    const AVPixFmtDescriptor* d = av_pix_fmt_desc_get((enum AVPixelFormat)fr.pix_fmt);
    f->sws_thumb = sws_getCachedContext(f->sws_thumb,
                                        fr.width, fr.height, (enum AVPixelFormat)fr.pix_fmt,
                                        out_w, out_h, AV_PIX_FMT_BGRA, SWS_BILINEAR,
                                        NULL, NULL, NULL);
    if (!f->sws_thumb && d && (d->flags & AV_PIX_FMT_FLAG_BAYER)) {
        f->sws_thumb = sws_getCachedContext(f->sws_thumb,
                                            fr.width, fr.height, (enum AVPixelFormat)fr.pix_fmt,
                                            out_w, out_h, AV_PIX_FMT_BGRA, SWS_FAST_BILINEAR,
                                            NULL, NULL, NULL);
    }
    if (!f->sws_thumb) return AVERROR(ENOMEM);

    uint8_t* dst[4] = { out, NULL, NULL, NULL };
    int dst_stride[4] = { out_w * 4, 0, 0, 0 };
    int scaled = sws_scale(f->sws_thumb, (const uint8_t* const*)fr.data, fr.linesize, 0, fr.height,
                           dst, dst_stride);
    if (scaled <= 0) return AVERROR_INVALIDDATA;

    /* WinUI bitmaps are premultiplied BGRA8: preserve true alpha when present, otherwise force opaque */
    size_t n = (size_t)out_w * (size_t)out_h;
    if (fr.has_alpha) {
        for (size_t i = 0; i < n; i++) {
            uint8_t a = out[i * 4 + 3];
            if (a == 0) {
                out[i * 4 + 0] = 0;
                out[i * 4 + 1] = 0;
                out[i * 4 + 2] = 0;
            } else if (a < 255) {
                out[i * 4 + 0] = (uint8_t)((out[i * 4 + 0] * a + 127) / 255);
                out[i * 4 + 1] = (uint8_t)((out[i * 4 + 1] * a + 127) / 255);
                out[i * 4 + 2] = (uint8_t)((out[i * 4 + 2] * a + 127) / 255);
            }
        }
    } else {
        for (size_t i = 0; i < n; i++) out[i * 4 + 3] = 255;
    }
    return 1;
}

int32_t ffp_read_attached_pic(const char* utf8_path, uint8_t* out, int32_t max_bytes)
{
    if (!utf8_path || !utf8_path[0]) return 0;

    AVFormatContext* fmt = NULL;
    if (avformat_open_input(&fmt, utf8_path, NULL, NULL) < 0) return 0;
    avformat_find_stream_info(fmt, NULL);

    int32_t result = 0;
    for (unsigned i = 0; i < fmt->nb_streams; i++) {
        AVStream* st = fmt->streams[i];
        if ((st->disposition & AV_DISPOSITION_ATTACHED_PIC) &&
            st->attached_pic.data && st->attached_pic.size > 0) {
            result = st->attached_pic.size;
            if (out && max_bytes > 0) {
                int32_t to_copy = result < max_bytes ? result : max_bytes;
                memcpy(out, st->attached_pic.data, (size_t)to_copy);
            }
            break;
        }
    }

    avformat_close_input(&fmt);
    return result;
}

int32_t ffp_read_embedded_markers(const char* utf8_path, char* out, int32_t max_bytes)
{
    if (!utf8_path || !utf8_path[0]) return 0;

    AVFormatContext* fmt = NULL;
    if (avformat_open_input(&fmt, utf8_path, NULL, NULL) < 0) return 0;

    const AVDictionaryEntry* tag = av_dict_get(fmt->metadata, "proplayer_markers", NULL, 0);
    if (!tag) {
        for (unsigned i = 0; i < fmt->nb_streams; i++) {
            tag = av_dict_get(fmt->streams[i]->metadata, "proplayer_markers", NULL, 0);
            if (tag) break;
        }
    }

    if (tag && tag->value && tag->value[0]) {
        int32_t len = (int32_t)strlen(tag->value);
        if (out && max_bytes > 0) {
            int32_t to_copy = len < (max_bytes - 1) ? len : (max_bytes - 1);
            memcpy(out, tag->value, (size_t)to_copy);
            out[to_copy] = '\0';
        }
        avformat_close_input(&fmt);
        return len;
    }

    /* Fallback: expose standard container chapters (e.g. DaVinci Resolve / Premiere / MKV / MP4). */
    int32_t result = 0;
    if (fmt->nb_chapters > 0) {
        size_t cap = 256;
        char* buf = (char*)av_malloc(cap);
        if (buf) {
            size_t pos = 0;
            const char* hdr = "CHAPTERS\n";
            size_t hdr_len = strlen(hdr);
            memcpy(buf, hdr, hdr_len);
            pos = hdr_len;

            for (unsigned i = 0; i < fmt->nb_chapters; i++) {
                AVChapter* ch = fmt->chapters[i];
                int64_t start_us = av_rescale_q(ch->start, ch->time_base, AV_TIME_BASE_Q);
                if (start_us < 0) start_us = 0;
                const AVDictionaryEntry* t = av_dict_get(ch->metadata, "title", NULL, 0);
                const char* title = (t && t->value) ? t->value : "";
                size_t need = pos + 48 + strlen(title) + 4;
                if (need > cap) {
                    size_t ncap = cap * 2;
                    while (ncap < need) ncap *= 2;
                    char* nb = (char*)av_realloc(buf, ncap);
                    if (!nb) break;
                    buf = nb;
                    cap = ncap;
                }
                int w = snprintf(buf + pos, cap - pos, "%lld\t", (long long)start_us);
                if (w > 0) pos += (size_t)w;
                for (const char* p = title; *p; p++) {
                    buf[pos++] = (*p == '\n' || *p == '\r' || *p == '\t') ? ' ' : *p;
                }
                buf[pos++] = '\n';
            }
            buf[pos] = '\0';
            result = (int32_t)pos;
            if (out && max_bytes > 0) {
                int32_t to_copy = result < (max_bytes - 1) ? result : (max_bytes - 1);
                memcpy(out, buf, (size_t)to_copy);
                out[to_copy] = '\0';
            }
            av_free(buf);
        }
    }

    avformat_close_input(&fmt);
    return result;
}

static int parse_chapters_spec(AVFormatContext* ofmt, const char* spec)
{
    if (!spec || !spec[0]) return 0;

    int count = 0;
    for (const char* p = spec; *p; p++) {
        if (*p == '\n') count++;
    }
    if (count <= 0) return 0;

    AVChapter** list = (AVChapter**)av_calloc((size_t)count, sizeof(AVChapter*));
    if (!list) return AVERROR(ENOMEM);

    int idx = 0;
    const char* line = spec;
    while (*line && idx < count) {
        const char* nl = strchr(line, '\n');
        size_t line_len = nl ? (size_t)(nl - line) : strlen(line);
        if (line_len > 0) {
            const char* t1 = (const char*)memchr(line, '\t', line_len);
            if (t1) {
                size_t rem1 = line_len - (size_t)(t1 - line) - 1;
                const char* t2 = (const char*)memchr(t1 + 1, '\t', rem1);
                if (t2) {
                    long long start_us = _strtoi64(line, NULL, 10);
                    long long end_us = _strtoi64(t1 + 1, NULL, 10);
                    if (end_us <= start_us) end_us = start_us + 1000000LL;
                    size_t title_len = line_len - (size_t)(t2 - line) - 1;
                    char* title = (char*)av_malloc(title_len + 1);
                    if (title) {
                        memcpy(title, t2 + 1, title_len);
                        title[title_len] = '\0';
                        AVChapter* ch = (AVChapter*)av_mallocz(sizeof(AVChapter));
                        if (ch) {
                            ch->id = idx + 1;
                            ch->time_base.num = 1;
                            ch->time_base.den = 1000000;
                            ch->start = start_us;
                            ch->end = end_us;
                            av_dict_set(&ch->metadata, "title", title, 0);
                            list[idx++] = ch;
                        }
                        av_free(title);
                    }
                }
            }
        }
        if (!nl) break;
        line = nl + 1;
    }

    if (idx > 0) {
        ofmt->chapters = list;
        ofmt->nb_chapters = (unsigned)idx;
    } else {
        av_free(list);
    }
    return 0;
}

int32_t ffp_embed_markers(const char* utf8_src_path, const char* utf8_tmp_path,
                          const char* markers_json, const char* chapters_spec)
{
    if (!utf8_src_path || !utf8_src_path[0] || !utf8_tmp_path || !utf8_tmp_path[0])
        return AVERROR(EINVAL);

    AVFormatContext* ifmt = NULL;
    AVFormatContext* ofmt = NULL;
    AVPacket* pkt = NULL;
    int* stream_map = NULL;
    AVDictionary* opts = NULL;
    int ret = 0;

    ret = avformat_open_input(&ifmt, utf8_src_path, NULL, NULL);
    if (ret < 0) goto cleanup;

    ret = avformat_find_stream_info(ifmt, NULL);
    if (ret < 0) goto cleanup;

    ret = avformat_alloc_output_context2(&ofmt, NULL, NULL, utf8_tmp_path);
    if (ret < 0 || !ofmt) {
        if (ret >= 0) ret = AVERROR_UNKNOWN;
        goto cleanup;
    }

    stream_map = (int*)av_malloc(sizeof(int) * (ifmt->nb_streams > 0 ? ifmt->nb_streams : 1));
    if (!stream_map) { ret = AVERROR(ENOMEM); goto cleanup; }

    int out_idx = 0;
    for (unsigned i = 0; i < ifmt->nb_streams; i++) {
        AVStream* in_st = ifmt->streams[i];
        enum AVMediaType t = in_st->codecpar->codec_type;
        if (t != AVMEDIA_TYPE_VIDEO && t != AVMEDIA_TYPE_AUDIO && t != AVMEDIA_TYPE_SUBTITLE) {
            stream_map[i] = -1;
            continue;
        }
        AVStream* out_st = avformat_new_stream(ofmt, NULL);
        if (!out_st) { ret = AVERROR(ENOMEM); goto cleanup; }

        ret = avcodec_parameters_copy(out_st->codecpar, in_st->codecpar);
        if (ret < 0) goto cleanup;
        out_st->codecpar->codec_tag = 0;
        out_st->time_base = in_st->time_base;
        out_st->disposition = in_st->disposition;
        av_dict_copy(&out_st->metadata, in_st->metadata, 0);
        stream_map[i] = out_idx++;
    }

    if (out_idx == 0) { ret = AVERROR_STREAM_NOT_FOUND; goto cleanup; }

    av_dict_copy(&ofmt->metadata, ifmt->metadata, 0);
    if (markers_json && markers_json[0]) {
        av_dict_set(&ofmt->metadata, "proplayer_markers", markers_json, 0);
        /* Vorbis/Opus/FLAC containers read stream-level tags; mirror onto stream 0 when audio-only. */
        if (ofmt->nb_streams > 0 && ofmt->streams[0]->codecpar->codec_type == AVMEDIA_TYPE_AUDIO)
            av_dict_set(&ofmt->streams[0]->metadata, "proplayer_markers", markers_json, 0);
    } else {
        av_dict_set(&ofmt->metadata, "proplayer_markers", NULL, 0);
        for (unsigned i = 0; i < ofmt->nb_streams; i++)
            av_dict_set(&ofmt->streams[i]->metadata, "proplayer_markers", NULL, 0);
    }

    if (chapters_spec && chapters_spec[0])
        parse_chapters_spec(ofmt, chapters_spec);

    if (!(ofmt->oformat->flags & AVFMT_NOFILE)) {
        ret = avio_open(&ofmt->pb, utf8_tmp_path, AVIO_FLAG_WRITE);
        if (ret < 0) goto cleanup;
    }

    /* Enable custom metadata tags in MP4/MOV/M4A containers. */
    if (ofmt->oformat->name &&
        (strstr(ofmt->oformat->name, "mp4") || strstr(ofmt->oformat->name, "mov") || strstr(ofmt->oformat->name, "ipod"))) {
        av_dict_set(&opts, "movflags", "use_metadata_tags", 0);
    }

    ret = avformat_write_header(ofmt, &opts);
    if (ret < 0) goto cleanup;

    pkt = av_packet_alloc();
    if (!pkt) { ret = AVERROR(ENOMEM); goto cleanup; }

    while (av_read_frame(ifmt, pkt) >= 0) {
        int mapped = (pkt->stream_index >= 0 && (unsigned)pkt->stream_index < ifmt->nb_streams)
            ? stream_map[pkt->stream_index]
            : -1;
        if (mapped < 0) {
            av_packet_unref(pkt);
            continue;
        }
        AVStream* in_st = ifmt->streams[pkt->stream_index];
        AVStream* out_st = ofmt->streams[mapped];
        pkt->stream_index = mapped;
        av_packet_rescale_ts(pkt, in_st->time_base, out_st->time_base);
        pkt->pos = -1;

        ret = av_interleaved_write_frame(ofmt, pkt);
        av_packet_unref(pkt);
        if (ret < 0) goto cleanup;
    }

    ret = av_write_trailer(ofmt);

cleanup:
    av_dict_free(&opts);
    if (pkt) av_packet_free(&pkt);
    if (stream_map) av_free(stream_map);
    if (ofmt) {
        if (!(ofmt->oformat->flags & AVFMT_NOFILE) && ofmt->pb)
            avio_closep(&ofmt->pb);
        avformat_free_context(ofmt);
    }
    if (ifmt) avformat_close_input(&ifmt);
    return ret;
}