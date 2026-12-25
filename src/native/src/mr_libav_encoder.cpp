#include "mr_libav_encoder.hpp"

#include <algorithm>
#include <cstring>
#include <memory>
#include <mutex>
#include <string>

#if defined(MR_HAS_LIBAV) && MR_HAS_LIBAV

extern "C" {
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <libavutil/avutil.h>
#include <libavutil/error.h>
#include <libavutil/imgutils.h>
#include <libavutil/opt.h>
#include <libswscale/swscale.h>
}

namespace modular_render::native {

namespace {

std::string av_err_str(int errnum) {
    char buf[AV_ERROR_MAX_STRING_SIZE] = {};
    av_strerror(errnum, buf, sizeof(buf));
    return std::string(buf);
}

const AVCodec* find_codec_for_request(const char* requested_name, const char* container_format) {
    if (requested_name != nullptr && requested_name[0] != '\0') {
        if (const AVCodec* exact = avcodec_find_encoder_by_name(requested_name)) {
            return exact;
        }
    }

    const std::string fmt = container_format ? std::string(container_format) : std::string("mp4");
    if (fmt == "webm") {
        if (const AVCodec* vp9 = avcodec_find_encoder_by_name("libvpx-vp9")) return vp9;
        if (const AVCodec* vp8 = avcodec_find_encoder_by_name("libvpx")) return vp8;
        if (const AVCodec* by_id = avcodec_find_encoder(AV_CODEC_ID_VP9)) return by_id;
    }

    if (const AVCodec* x264 = avcodec_find_encoder_by_name("libx264")) return x264;
    if (const AVCodec* h264 = avcodec_find_encoder(AV_CODEC_ID_H264)) return h264;
    if (const AVCodec* mpeg4 = avcodec_find_encoder(AV_CODEC_ID_MPEG4)) return mpeg4;
    return nullptr;
}

} // namespace

struct LibavVideoEncoder::Impl {
    AVFormatContext* fmt_ctx = nullptr;
    AVCodecContext* codec_ctx = nullptr;
    AVStream* stream = nullptr;
    AVFrame* yuv_frame = nullptr;
    AVPacket* packet = nullptr;
    SwsContext* sws_ctx = nullptr;
    int32_t width = 0;
    int32_t height = 0;
    int64_t next_pts = 0;
    bool header_written = false;
    bool finished = false;

    void cleanup() {
        if (sws_ctx != nullptr) {
            sws_freeContext(sws_ctx);
            sws_ctx = nullptr;
        }
        if (packet != nullptr) {
            av_packet_free(&packet);
        }
        if (yuv_frame != nullptr) {
            av_frame_free(&yuv_frame);
        }
        if (codec_ctx != nullptr) {
            avcodec_free_context(&codec_ctx);
        }
        if (fmt_ctx != nullptr) {
            if (fmt_ctx->oformat != nullptr && !(fmt_ctx->oformat->flags & AVFMT_NOFILE) && fmt_ctx->pb != nullptr) {
                avio_closep(&fmt_ctx->pb);
            }
            avformat_free_context(fmt_ctx);
            fmt_ctx = nullptr;
        }
        stream = nullptr;
    }

    int32_t drain_packets(std::string& error_out) {
        while (true) {
            const int ret = avcodec_receive_packet(codec_ctx, packet);
            if (ret == AVERROR(EAGAIN) || ret == AVERROR_EOF) {
                return MR_OK;
            }
            if (ret < 0) {
                error_out = "avcodec_receive_packet failed: " + av_err_str(ret);
                return MR_ERR_ENCODE;
            }

            av_packet_rescale_ts(packet, codec_ctx->time_base, stream->time_base);
            packet->stream_index = stream->index;

            const int write_ret = av_interleaved_write_frame(fmt_ctx, packet);
            av_packet_unref(packet);
            if (write_ret < 0) {
                error_out = "av_interleaved_write_frame failed: " + av_err_str(write_ret);
                return MR_ERR_IO;
            }
        }
    }
};

bool LibavVideoEncoder::is_compiled() { return true; }

std::string LibavVideoEncoder::version_string() {
    const unsigned v = avcodec_version();
    return "libavcodec " + std::to_string(AV_VERSION_MAJOR(v)) + "."
        + std::to_string(AV_VERSION_MINOR(v)) + "."
        + std::to_string(AV_VERSION_MICRO(v));
}

bool LibavVideoEncoder::has_codec(const char* codec_name) {
    if (codec_name == nullptr || codec_name[0] == '\0') {
        return false;
    }
    return avcodec_find_encoder_by_name(codec_name) != nullptr;
}

LibavVideoEncoder* LibavVideoEncoder::create(
    const MrVideoConfig& config,
    std::string& resolved_codec,
    std::string& error_out) {
    if (config.output_path == nullptr || config.output_path[0] == '\0') {
        error_out = "Output path is required.";
        return nullptr;
    }
    if (config.width <= 0 || config.height <= 0 ||
        config.width > 16384 || config.height > 16384 ||
        (config.width % 2) != 0 || (config.height % 2) != 0) {
        error_out = "Width and height must be positive even integers <= 16384 for YUV420P encoding.";
        return nullptr;
    }
    if (config.fps <= 0 || config.fps > 240) {
        error_out = "FPS must be in [1, 240].";
        return nullptr;
    }

    static std::once_flag log_init_flag;
    std::call_once(log_init_flag, []() { av_log_set_level(AV_LOG_ERROR); });

    auto encoder = std::unique_ptr<LibavVideoEncoder>(new LibavVideoEncoder());
    auto* impl = new Impl();
    encoder->impl_ = impl;
    impl->width = config.width;
    impl->height = config.height;

    const char* fmt_name = (config.container_format != nullptr && config.container_format[0] != '\0')
        ? config.container_format
        : nullptr;
    if (fmt_name != nullptr && std::strcmp(fmt_name, "mkv") == 0) {
        fmt_name = "matroska";
    }

    int ret = avformat_alloc_output_context2(&impl->fmt_ctx, nullptr, fmt_name, config.output_path);
    if (ret < 0 || impl->fmt_ctx == nullptr) {
        ret = avformat_alloc_output_context2(&impl->fmt_ctx, nullptr, nullptr, config.output_path);
    }
    if (ret < 0 || impl->fmt_ctx == nullptr) {
        error_out = "avformat_alloc_output_context2 failed: " + av_err_str(ret);
        return nullptr;
    }

    const AVCodec* codec = find_codec_for_request(config.codec_name, config.container_format);
    if (codec == nullptr) {
        error_out = std::string("Requested encoder not found in libavcodec: ")
            + (config.codec_name ? config.codec_name : "<default>");
        return nullptr;
    }
    resolved_codec = codec->name ? codec->name : "unknown";

    impl->stream = avformat_new_stream(impl->fmt_ctx, nullptr);
    if (impl->stream == nullptr) {
        error_out = "Failed to allocate AVStream.";
        return nullptr;
    }

    impl->codec_ctx = avcodec_alloc_context3(codec);
    if (impl->codec_ctx == nullptr) {
        error_out = "Failed to allocate AVCodecContext.";
        return nullptr;
    }

    impl->codec_ctx->codec_id = codec->id;
    impl->codec_ctx->width = config.width;
    impl->codec_ctx->height = config.height;
    impl->codec_ctx->time_base = AVRational{1, config.fps};
    impl->codec_ctx->framerate = AVRational{config.fps, 1};
    impl->codec_ctx->gop_size = std::max(1, config.fps);
    impl->codec_ctx->pix_fmt = AV_PIX_FMT_YUV420P;

    if (config.bitrate_kbps > 0) {
        impl->codec_ctx->bit_rate = static_cast<int64_t>(config.bitrate_kbps) * 1000;
    } else if (codec->id == AV_CODEC_ID_MPEG4) {
        impl->codec_ctx->bit_rate = std::max<int64_t>(2000000, static_cast<int64_t>(config.width) * config.height * 4);
    }

    if (impl->fmt_ctx->oformat != nullptr && (impl->fmt_ctx->oformat->flags & AVFMT_GLOBALHEADER)) {
        impl->codec_ctx->flags |= AV_CODEC_FLAG_GLOBAL_HEADER;
    }

    AVDictionary* codec_opts = nullptr;
    const int clamped_crf = std::clamp(config.crf, 0, 51);
    const std::string crf_str = std::to_string(clamped_crf);
    if (codec->id == AV_CODEC_ID_H264 || codec->id == AV_CODEC_ID_HEVC) {
        av_dict_set(&codec_opts, "crf", crf_str.c_str(), 0);
        av_dict_set(&codec_opts, "preset", "medium", 0);
    } else if (codec->id == AV_CODEC_ID_VP9 || codec->id == AV_CODEC_ID_VP8) {
        av_dict_set(&codec_opts, "crf", crf_str.c_str(), 0);
        if (config.bitrate_kbps <= 0) {
            av_dict_set(&codec_opts, "b", "0", 0);
        }
    }

    ret = avcodec_open2(impl->codec_ctx, codec, &codec_opts);
    av_dict_free(&codec_opts);
    if (ret < 0) {
        error_out = "avcodec_open2 failed (" + resolved_codec + "): " + av_err_str(ret);
        return nullptr;
    }

    ret = avcodec_parameters_from_context(impl->stream->codecpar, impl->codec_ctx);
    if (ret < 0) {
        error_out = "avcodec_parameters_from_context failed: " + av_err_str(ret);
        return nullptr;
    }
    impl->stream->time_base = impl->codec_ctx->time_base;

    impl->yuv_frame = av_frame_alloc();
    impl->packet = av_packet_alloc();
    if (impl->yuv_frame == nullptr || impl->packet == nullptr) {
        error_out = "Failed to allocate AVFrame / AVPacket.";
        return nullptr;
    }

    impl->yuv_frame->format = impl->codec_ctx->pix_fmt;
    impl->yuv_frame->width = config.width;
    impl->yuv_frame->height = config.height;
    ret = av_frame_get_buffer(impl->yuv_frame, 32);
    if (ret < 0) {
        error_out = "av_frame_get_buffer failed: " + av_err_str(ret);
        return nullptr;
    }

    impl->sws_ctx = sws_getContext(
        config.width,
        config.height,
        AV_PIX_FMT_RGBA,
        config.width,
        config.height,
        impl->codec_ctx->pix_fmt,
        SWS_BILINEAR,
        nullptr,
        nullptr,
        nullptr);
    if (impl->sws_ctx == nullptr) {
        error_out = "sws_getContext failed for RGBA -> YUV420P.";
        return nullptr;
    }

    if (impl->fmt_ctx->oformat != nullptr && !(impl->fmt_ctx->oformat->flags & AVFMT_NOFILE)) {
        ret = avio_open(&impl->fmt_ctx->pb, config.output_path, AVIO_FLAG_WRITE);
        if (ret < 0) {
            error_out = "avio_open failed for '" + std::string(config.output_path) + "': " + av_err_str(ret);
            return nullptr;
        }
    }

    AVDictionary* mux_opts = nullptr;
    if (impl->fmt_ctx->oformat != nullptr &&
        impl->fmt_ctx->oformat->name != nullptr &&
        std::strstr(impl->fmt_ctx->oformat->name, "mp4") != nullptr) {
        av_dict_set(&mux_opts, "movflags", "+faststart", 0);
    }

    ret = avformat_write_header(impl->fmt_ctx, &mux_opts);
    av_dict_free(&mux_opts);
    if (ret < 0) {
        error_out = "avformat_write_header failed: " + av_err_str(ret);
        return nullptr;
    }

    impl->header_written = true;
    return encoder.release();
}

LibavVideoEncoder::~LibavVideoEncoder() {
    if (impl_ != nullptr) {
        impl_->cleanup();
        delete impl_;
        impl_ = nullptr;
    }
}

int32_t LibavVideoEncoder::write_rgba8(const uint8_t* rgba_data, int32_t byte_length, std::string& error_out) {
    if (impl_ == nullptr || impl_->finished) {
        error_out = "Encoder is not open.";
        return MR_ERR_STATE;
    }
    const int64_t expected_bytes = static_cast<int64_t>(impl_->width) * impl_->height * 4;
    if (rgba_data == nullptr || byte_length < expected_bytes) {
        error_out = "Invalid RGBA8 frame buffer length.";
        return MR_ERR_INVALID_ARG;
    }

    int ret = av_frame_make_writable(impl_->yuv_frame);
    if (ret < 0) {
        error_out = "av_frame_make_writable failed: " + av_err_str(ret);
        return MR_ERR_ENCODE;
    }

    const uint8_t* src_slices[1] = {rgba_data};
    const int src_strides[1] = {impl_->width * 4};
    sws_scale(
        impl_->sws_ctx,
        src_slices,
        src_strides,
        0,
        impl_->height,
        impl_->yuv_frame->data,
        impl_->yuv_frame->linesize);

    impl_->yuv_frame->pts = impl_->next_pts++;
    ret = avcodec_send_frame(impl_->codec_ctx, impl_->yuv_frame);
    if (ret < 0) {
        error_out = "avcodec_send_frame failed: " + av_err_str(ret);
        return MR_ERR_ENCODE;
    }

    return impl_->drain_packets(error_out);
}

int32_t LibavVideoEncoder::finish(std::string& error_out) {
    if (impl_ == nullptr || impl_->finished) {
        return MR_OK;
    }
    impl_->finished = true;

    int ret = avcodec_send_frame(impl_->codec_ctx, nullptr);
    if (ret < 0 && ret != AVERROR_EOF) {
        error_out = "Failed to flush encoder: " + av_err_str(ret);
        impl_->cleanup();
        return MR_ERR_ENCODE;
    }

    const int32_t drain_status = impl_->drain_packets(error_out);
    if (drain_status != MR_OK) {
        impl_->cleanup();
        return drain_status;
    }

    if (impl_->header_written) {
        ret = av_write_trailer(impl_->fmt_ctx);
        if (ret < 0) {
            error_out = "av_write_trailer failed: " + av_err_str(ret);
            impl_->cleanup();
            return MR_ERR_IO;
        }
    }

    impl_->cleanup();
    return MR_OK;
}

} // namespace modular_render::native

#else

namespace modular_render::native {

struct LibavVideoEncoder::Impl {};

bool LibavVideoEncoder::is_compiled() { return false; }

std::string LibavVideoEncoder::version_string() { return "disabled"; }

bool LibavVideoEncoder::has_codec(const char*) { return false; }

LibavVideoEncoder* LibavVideoEncoder::create(const MrVideoConfig&, std::string&, std::string& error_out) {
    error_out = "Native libav video encoder was not enabled in this build (FFmpeg dev libraries not linked).";
    return nullptr;
}

LibavVideoEncoder::~LibavVideoEncoder() = default;

int32_t LibavVideoEncoder::write_rgba8(const uint8_t*, int32_t, std::string& error_out) {
    error_out = "Native libav video encoder unavailable.";
    return MR_ERR_UNAVAILABLE;
}

int32_t LibavVideoEncoder::finish(std::string& error_out) {
    error_out = "Native libav video encoder unavailable.";
    return MR_ERR_UNAVAILABLE;
}

} // namespace modular_render::native

#endif
