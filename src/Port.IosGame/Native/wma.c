#include <AudioToolbox/AudioToolbox.h>
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>

static int write_frames(AVCodecContext *decoder, AVFrame *frame, ExtAudioFileRef output)
{
    int result;
    while ((result = avcodec_receive_frame(decoder, frame)) >= 0) {
        if (frame->format != AV_SAMPLE_FMT_FLTP || frame->ch_layout.nb_channels != 2 ||
            frame->sample_rate != 44100)
            return AVERROR_INVALIDDATA;

        // AudioBufferList declares one buffer. Allocate space for both channel planes.
        struct {
            UInt32 count;
            AudioBuffer buffers[2];
        } planes = { 2, {
            { 1, (UInt32)(frame->nb_samples * sizeof(float)), frame->extended_data[0] },
            { 1, (UInt32)(frame->nb_samples * sizeof(float)), frame->extended_data[1] }
        }};
        OSStatus status = ExtAudioFileWrite(output, frame->nb_samples, (AudioBufferList *)&planes);
        if (status)
            return status;
    }
    return result == AVERROR(EAGAIN) || result == AVERROR_EOF ? 0 : result;
}

int ilomilo_convert_wma(const char *source, const char *destination)
{
    AVFormatContext *input = NULL;
    AVCodecContext *decoder = NULL;
    AVPacket *packet = NULL;
    AVFrame *frame = NULL;
    ExtAudioFileRef output = NULL;
    CFURLRef url = NULL;
    int result = avformat_open_input(&input, source, av_find_input_format("asf"), NULL);
    if (result < 0)
        goto done;

    result = avformat_find_stream_info(input, NULL);
    if (result < 0)
        goto done;
    const AVCodec *codec = NULL;
    int stream = av_find_best_stream(input, AVMEDIA_TYPE_AUDIO, -1, -1, &codec, 0);
    if (stream < 0 || !codec || codec->id != AV_CODEC_ID_WMAV2) {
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

    AudioStreamBasicDescription aac = {
        .mSampleRate = 44100, .mFormatID = kAudioFormatMPEG4AAC,
        .mFramesPerPacket = 1024, .mChannelsPerFrame = 2
    };
    url = CFURLCreateFromFileSystemRepresentation(NULL, (const UInt8 *)destination,
                                                  strlen(destination), false);
    if (!url) {
        result = AVERROR(ENOMEM);
        goto done;
    }
    result = ExtAudioFileCreateWithURL(url, kAudioFileM4AType, &aac, NULL, 0, &output);
    if (result)
        goto done;

    AudioStreamBasicDescription pcm = {
        .mSampleRate = 44100,
        .mFormatID = kAudioFormatLinearPCM,
        .mFormatFlags = kAudioFormatFlagsNativeFloatPacked | kAudioFormatFlagIsNonInterleaved,
        .mBytesPerPacket = sizeof(float),
        .mFramesPerPacket = 1,
        .mBytesPerFrame = sizeof(float),
        .mChannelsPerFrame = 2,
        .mBitsPerChannel = 32
    };
    result = ExtAudioFileSetProperty(output, kExtAudioFileProperty_ClientDataFormat, sizeof(pcm), &pcm);
    if (result)
        goto done;

    while ((result = av_read_frame(input, packet)) >= 0) {
        if (packet->stream_index == stream) {
            result = avcodec_send_packet(decoder, packet);
            if (!result)
                result = write_frames(decoder, frame, output);
        }
        av_packet_unref(packet);
        if (result)
            goto done;
    }
    if (result == AVERROR_EOF) {
        result = avcodec_send_packet(decoder, NULL);
        if (!result)
            result = write_frames(decoder, frame, output);
    }

done:
    if (output) {
        OSStatus status = ExtAudioFileDispose(output);
        if (!result)
            result = status;
    }
    if (url)
        CFRelease(url);
    av_frame_free(&frame);
    av_packet_free(&packet);
    avcodec_free_context(&decoder);
    avformat_close_input(&input);
    return result;
}
