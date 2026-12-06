#include <GLES3/gl3.h>
#include <cstdint>
#include <cstdlib>
#include "basisu_transcoder.h"

extern "C" GLuint quest_model_texture(const uint8_t *data, uint32_t size)
{
    static const bool initialized = [] { basist::basisu_transcoder_init(); return true; }();
    (void)initialized;
    basist::ktx2_transcoder texture;
    if (!texture.init(data, size) || texture.get_faces() != 1 || texture.get_layers() > 1)
        return 0;
    GLint max_size;
    glGetIntegerv(GL_MAX_TEXTURE_SIZE, &max_size);
    const uint32_t width = texture.get_width(), height = texture.get_height();
    if (!width || !height || width > (uint32_t)max_size || height > (uint32_t)max_size ||
        width > 4096 || height > 4096 || !texture.start_transcoding())
        return 0;
    const uint32_t blocks = ((width + 3) / 4) * ((height + 3) / 4);
    const uint32_t bytes = blocks * 16;
    void *pixels = std::malloc(bytes);
    if (!pixels)
        return 0;
    GLuint name = 0;
    if (texture.transcode_image_level(0, 0, 0, pixels, blocks, basist::transcoder_texture_format::cTFETC2_RGBA)) {
        glGenTextures(1, &name);
        glBindTexture(GL_TEXTURE_2D, name);
        glCompressedTexImage2D(GL_TEXTURE_2D, 0, GL_COMPRESSED_SRGB8_ALPHA8_ETC2_EAC, width, height,
            0, bytes, pixels);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
        if (glGetError() != GL_NO_ERROR) {
            glDeleteTextures(1, &name);
            name = 0;
        }
    }
    std::free(pixels);
    return name;
}
