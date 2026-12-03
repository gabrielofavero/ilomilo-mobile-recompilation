#include <stdbool.h>
#include <stdio.h>
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <libswresample/swresample.h>

static int write_samples(AVCodecContext *decoder, AVFrame *frame, SwrContext *pcm, AVIOContext *output,
                         uint8_t **samples, unsigned int *capacity)
{
    int result;
    while ((result = avcodec_receive_frame(decoder, frame)) >= 0) {
        int channels = decoder->ch_layout.nb_channels;
        if (frame->format != decoder->sample_fmt || frame->sample_rate != decoder->sample_rate ||
            frame->ch_layout.nb_channels != channels || frame->nb_samples <= 0)
            return AVERROR_INVALIDDATA;

        // One WMA superframe can contain several decoded blocks.
        int bytes = av_samples_get_buffer_size(NULL, channels, frame->nb_samples, AV_SAMPLE_FMT_S16, 1);
        if (bytes < 0)
            return bytes;
        av_fast_malloc(samples, capacity, bytes);
        if (!*samples)
            return AVERROR(ENOMEM);
        const uint8_t *planes[] = { frame->extended_data[0], channels == 2 ? frame->extended_data[1] : NULL };
        result = swr_convert(pcm, samples, frame->nb_samples, planes, frame->nb_samples);
        if (result != frame->nb_samples)
            return result < 0 ? result : AVERROR_INVALIDDATA;
        avio_write(output, *samples, bytes);
        if (output->error < 0)
            return output->error;
    }
    return (result == AVERROR(EAGAIN) || result == AVERROR_EOF) ? 0 : result;
}

static void write_wave_header(AVIOContext *output, uint32_t size, int channels, int sample_rate)
{
    avio_write(output, (const uint8_t *)"RIFF", 4);
    avio_wl32(output, size + 36);
    avio_write(output, (const uint8_t *)"WAVEfmt ", 8);
    avio_wl32(output, 16);
    avio_wl16(output, 1);
    avio_wl16(output, channels);
    avio_wl32(output, sample_rate);
    avio_wl32(output, sample_rate * channels * 2);
    avio_wl16(output, channels * 2);
    avio_wl16(output, 16);
    avio_write(output, (const uint8_t *)"data", 4);
    avio_wl32(output, size);
}

static int convert(const char *source, const char *destination, bool donor)
{
    AVFormatContext *input = NULL;
    AVCodecContext *decoder = NULL;
    AVPacket *packet = NULL;
    AVFrame *frame = NULL;
    SwrContext *pcm = NULL;
    AVIOContext *output = NULL;
    uint8_t *samples = NULL;
    unsigned int capacity = 0;
    int result = avformat_open_input(&input, source, av_find_input_format(donor ? "wav" : "asf"), NULL);
    if (result < 0)
        goto done;
    if ((result = avformat_find_stream_info(input, NULL)) < 0)
        goto done;

    const AVCodec *codec = NULL;
    int stream = av_find_best_stream(input, AVMEDIA_TYPE_AUDIO, -1, -1, &codec, 0);
    if (stream < 0 || !codec || (donor ?
        codec->id != AV_CODEC_ID_ADPCM_MS && codec->id != AV_CODEC_ID_XMA2 && codec->id != AV_CODEC_ID_PCM_S16LE :
        codec->id != AV_CODEC_ID_WMAV2)) {
        result = AVERROR_INVALIDDATA;
        goto done;
    }
    decoder = avcodec_alloc_context3(codec);
    packet = av_packet_alloc();
    frame = av_frame_alloc();
    if (!decoder || !packet || !frame) {
        result = AVERROR(ENOMEM);
        goto done;
    }
    if ((result = avcodec_parameters_to_context(decoder, input->streams[stream]->codecpar)) < 0 ||
        (result = avcodec_open2(decoder, codec, NULL)) < 0)
        goto done;
    int channels = decoder->ch_layout.nb_channels;
    int sample_rate = decoder->sample_rate;
    if (donor ? channels < 1 || channels > 2 || sample_rate < 43000 || sample_rate > 45000 ||
        (decoder->sample_fmt != AV_SAMPLE_FMT_FLTP && decoder->sample_fmt != AV_SAMPLE_FMT_S16) :
        decoder->sample_fmt != AV_SAMPLE_FMT_FLTP || sample_rate != 44100 || channels != 2) {
        result = AVERROR_INVALIDDATA;
        goto done;
    }
    AVChannelLayout output_layout;
    av_channel_layout_default(&output_layout, channels);
    if ((result = swr_alloc_set_opts2(&pcm, &output_layout, AV_SAMPLE_FMT_S16, sample_rate,
            &decoder->ch_layout, decoder->sample_fmt, sample_rate, 0, NULL)) < 0 ||
        (result = swr_init(pcm)) < 0 ||
        (result = avio_open(&output, destination, AVIO_FLAG_WRITE)) < 0)
        goto done;
    write_wave_header(output, 0, channels, sample_rate);

    while ((result = av_read_frame(input, packet)) >= 0) {
        if (packet->stream_index == stream) {
            result = avcodec_send_packet(decoder, packet);
            if (!result)
                result = write_samples(decoder, frame, pcm, output, &samples, &capacity);
        }
        av_packet_unref(packet);
        if (result < 0)
            goto done;
    }
    if (result != AVERROR_EOF || (result = avcodec_send_packet(decoder, NULL)) < 0 ||
        (result = write_samples(decoder, frame, pcm, output, &samples, &capacity)) < 0)
        goto done;

    int64_t bytes = avio_tell(output) - 44;
    if (bytes <= 0 || bytes > UINT32_MAX - 36 || avio_seek(output, 0, SEEK_SET) != 0) {
        result = AVERROR_INVALIDDATA;
        goto done;
    }
    write_wave_header(output, (uint32_t)bytes, channels, sample_rate);

done:
    if (output) {
        int status = avio_closep(&output);
        if (!result)
            result = status;
    }
    swr_free(&pcm);
    av_free(samples);
    av_frame_free(&frame);
    av_packet_free(&packet);
    avcodec_free_context(&decoder);
    avformat_close_input(&input);
    return result;
}

__attribute__((visibility("default")))
int ilomilo_convert_wma(const char *source, const char *destination)
{
    return convert(source, destination, false);
}

__attribute__((visibility("default")))
int ilomilo_convert_donor_wav(const char *source, const char *destination)
{
    return convert(source, destination, true);
}
