#include <AudioToolbox/AudioToolbox.h>
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <math.h>

enum output_kind { phone_aac, donor_alac, effect_wav };

static int write_frames(AVCodecContext *decoder, AVFrame *frame, ExtAudioFileRef output,
                        enum output_kind kind, int16_t **scratch, unsigned int *scratch_size)
{
    int result;
    while ((result = avcodec_receive_frame(decoder, frame)) >= 0) {
        int channels = decoder->ch_layout.nb_channels;
        if (frame->format != decoder->sample_fmt || frame->ch_layout.nb_channels != channels ||
            frame->sample_rate != decoder->sample_rate)
            return AVERROR_INVALIDDATA;

        OSStatus status;
        if (kind == phone_aac) {
            struct {
                UInt32 count;
                AudioBuffer buffers[2];
            } planes = { 2, {
                { 1, (UInt32)(frame->nb_samples * sizeof(float)), frame->extended_data[0] },
                { 1, (UInt32)(frame->nb_samples * sizeof(float)), frame->extended_data[1] }
            }};
            status = ExtAudioFileWrite(output, frame->nb_samples, (const AudioBufferList *)&planes);
        } else {
            UInt32 bytes = (UInt32)(frame->nb_samples * channels * sizeof(int16_t));
            void *samples = frame->extended_data[0];
            if (frame->format == AV_SAMPLE_FMT_FLTP) {
                av_fast_malloc(scratch, scratch_size, bytes);
                if (!*scratch)
                    return AVERROR(ENOMEM);
                for (int channel = 0; channel < channels; channel++) {
                    const float *plane = (const float *)frame->extended_data[channel];
                    for (int i = 0; i < frame->nb_samples; i++) {
                        float value = fminf(32767.0f, fmaxf(-32768.0f, plane[i] * 32768.0f));
                        (*scratch)[i * channels + channel] = (int16_t)lrintf(value);
                    }
                }
                samples = *scratch;
            }
            AudioBufferList interleaved = { 1, {{ (UInt32)channels, bytes, samples }} };
            status = ExtAudioFileWrite(output, frame->nb_samples, &interleaved);
        }
        if (status)
            return status;
    }
    return result == AVERROR(EAGAIN) || result == AVERROR_EOF ? 0 : result;
}

static int convert(const char *source, const char *destination, enum output_kind kind)
{
    AVFormatContext *input = NULL;
    AVCodecContext *decoder = NULL;
    AVPacket *packet = NULL;
    AVFrame *frame = NULL;
    ExtAudioFileRef output = NULL;
    CFURLRef url = NULL;
    int16_t *scratch = NULL;
    unsigned int scratch_size = 0;
    int result = avformat_open_input(&input, source, av_find_input_format(kind == phone_aac ? "asf" : "wav"), NULL);
    if (result < 0)
        goto done;

    result = avformat_find_stream_info(input, NULL);
    if (result < 0)
        goto done;
    const AVCodec *codec = NULL;
    int stream = av_find_best_stream(input, AVMEDIA_TYPE_AUDIO, -1, -1, &codec, 0);
    if (stream < 0 || !codec || (kind == phone_aac ? codec->id != AV_CODEC_ID_WMAV2 :
        codec->id != AV_CODEC_ID_ADPCM_MS && codec->id != AV_CODEC_ID_XMA2 && codec->id != AV_CODEC_ID_PCM_S16LE)) {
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
    bool valid_channels = channels == 2 || (kind == effect_wav && channels == 1);
    if (!valid_channels || (kind == phone_aac ?
        decoder->sample_rate != 44100 || decoder->sample_fmt != AV_SAMPLE_FMT_FLTP :
        decoder->sample_rate < 43000 || decoder->sample_rate > 45000 ||
        (decoder->sample_fmt != AV_SAMPLE_FMT_FLTP && decoder->sample_fmt != AV_SAMPLE_FMT_S16))) {
        result = AVERROR_INVALIDDATA;
        goto done;
    }
    bool floating = kind == phone_aac;
    UInt32 pcm_bytes_per_frame = floating ? sizeof(float) : (UInt32)channels * sizeof(int16_t);
    AudioStreamBasicDescription pcm = {
        .mSampleRate = decoder->sample_rate,
        .mFormatID = kAudioFormatLinearPCM,
        .mFormatFlags = floating ? kAudioFormatFlagsNativeFloatPacked | kAudioFormatFlagIsNonInterleaved :
            kAudioFormatFlagIsSignedInteger | kAudioFormatFlagsNativeEndian | kAudioFormatFlagIsPacked,
        .mBytesPerPacket = pcm_bytes_per_frame,
        .mFramesPerPacket = 1,
        .mBytesPerFrame = pcm_bytes_per_frame,
        .mChannelsPerFrame = (UInt32)channels,
        .mBitsPerChannel = floating ? 32 : 16
    };
    AudioStreamBasicDescription encoded = kind == effect_wav ? pcm : (AudioStreamBasicDescription) {
        .mSampleRate = decoder->sample_rate, .mFormatID = floating ? kAudioFormatMPEG4AAC : kAudioFormatAppleLossless,
        .mFormatFlags = floating ? 0 : kAppleLosslessFormatFlag_16BitSourceData,
        .mFramesPerPacket = floating ? 1024 : 4096, .mChannelsPerFrame = 2
    };
    url = CFURLCreateFromFileSystemRepresentation(NULL, (const UInt8 *)destination, strlen(destination), false);
    if (!url) {
        result = AVERROR(ENOMEM);
        goto done;
    }
    result = ExtAudioFileCreateWithURL(url, kind == effect_wav ? kAudioFileWAVEType : kAudioFileM4AType,
                                       &encoded, NULL, 0, &output);
    if (result)
        goto done;

    result = ExtAudioFileSetProperty(output, kExtAudioFileProperty_ClientDataFormat, sizeof(pcm), &pcm);
    if (result)
        goto done;

    while ((result = av_read_frame(input, packet)) >= 0) {
        if (packet->stream_index == stream) {
            result = avcodec_send_packet(decoder, packet);
            if (!result)
                result = write_frames(decoder, frame, output, kind, &scratch, &scratch_size);
        }
        av_packet_unref(packet);
        if (result)
            goto done;
    }
    if (result == AVERROR_EOF) {
        result = avcodec_send_packet(decoder, NULL);
        if (!result)
            result = write_frames(decoder, frame, output, kind, &scratch, &scratch_size);
    }

done:
    if (output) {
        OSStatus status = ExtAudioFileDispose(output);
        if (!result)
            result = status;
    }
    if (url)
        CFRelease(url);
    av_free(scratch);
    av_frame_free(&frame);
    av_packet_free(&packet);
    avcodec_free_context(&decoder);
    avformat_close_input(&input);
    return result;
}

int ilomilo_convert_wma(const char *source, const char *destination)
{
    return convert(source, destination, phone_aac);
}

int ilomilo_convert_donor_wav(const char *source, const char *destination)
{
    return convert(source, destination, donor_alac);
}

int ilomilo_convert_effect_wav(const char *source, const char *destination)
{
    return convert(source, destination, effect_wav);
}
