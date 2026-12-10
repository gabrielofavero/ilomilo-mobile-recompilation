#include "quest_models.h"
#include <android/log.h>
#include <math.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

#define CGLTF_IMPLEMENTATION
#include "cgltf-v1.15.h"

#define TAG "IlomiloQuest"
#define MAX_MODEL_BYTES (16u * 1024u * 1024u)
#define MAX_PRIMITIVES 64
#define MAX_VERTICES 262144
#define MODEL_RECHECK_INTERVAL 1000000000LL

extern GLuint quest_model_texture(const uint8_t *data, uint32_t size);

struct QuestModelPrimitive {
    GLuint vao, vertices, texture;
    GLsizei count;
    float color[4], cutoff;
    cgltf_alpha_mode alpha;
};

static void destroy_model(QuestControllerModel *model, bool current)
{
    if (current) {
        for (size_t i = 0; i < model->count; i++) {
            glDeleteVertexArrays(1, &model->primitives[i].vao);
            glDeleteBuffers(1, &model->primitives[i].vertices);
        }
        if (model->texture_count)
            glDeleteTextures((GLsizei)model->texture_count, model->textures);
    }
    free(model->primitives);
    free(model->textures);
    *model = (QuestControllerModel){0};
}

static GLuint load_texture(QuestControllerModel *model, const cgltf_data *data, const cgltf_texture *texture)
{
    GLuint *name = &model->textures[texture - data->textures];
    if (*name)
        return *name;
    const cgltf_image *image = texture->has_basisu ? texture->basisu_image : texture->image;
    if (image && image->buffer_view && image->buffer_view->size <= MAX_MODEL_BYTES)
        *name = quest_model_texture(cgltf_buffer_view_data(image->buffer_view), (uint32_t)image->buffer_view->size);
    return *name;
}

static bool upload_primitive(QuestControllerModel *model, const cgltf_data *data, const cgltf_primitive *source,
    const float transform[16])
{
    if (source->type != cgltf_primitive_type_triangles || source->has_draco_mesh_compression)
        return false;
    const cgltf_material *material = source->material;
    const cgltf_texture_view *base = material && material->has_pbr_metallic_roughness
        ? &material->pbr_metallic_roughness.base_color_texture : NULL;
    int uv_index = base ? base->texcoord : 0;
    if (base && base->has_transform && base->transform.has_texcoord)
        uv_index = base->transform.texcoord;
    const cgltf_accessor *positions = NULL, *uv = NULL;
    for (size_t i = 0; i < source->attributes_count; i++) {
        const cgltf_attribute *attribute = &source->attributes[i];
        if (attribute->type == cgltf_attribute_type_position)
            positions = attribute->data;
        if (attribute->type == cgltf_attribute_type_texcoord && attribute->index == uv_index)
            uv = attribute->data;
    }
    if (!positions || (base && base->texture && !uv))
        return false;
    const size_t count = source->indices ? source->indices->count : positions->count;
    if (!count || count > MAX_VERTICES || count % 3)
        return false;
    QuestModelPrimitive primitive = {.count = (GLsizei)count, .color = {1, 1, 1, 1}};
    if (material) {
        primitive.alpha = material->alpha_mode;
        primitive.cutoff = material->alpha_cutoff;
        if (base)
            for (int i = 0; i < 4; i++)
                primitive.color[i] = material->pbr_metallic_roughness.base_color_factor[i];
    }
    if (base && base->texture) {
        primitive.texture = load_texture(model, data, base->texture);
        if (!primitive.texture)
            return false;
    }

    const size_t bytes = count * 5 * sizeof(float);
    float *vertices = malloc(bytes);
    if (!vertices)
        return false;
    const cgltf_texture_transform *tex = base && base->has_transform ? &base->transform : NULL;
    const float cosine = tex ? cosf(tex->rotation) : 1, sine = tex ? sinf(tex->rotation) : 0;
    for (size_t i = 0; i < count; i++) {
        const size_t index = source->indices ? cgltf_accessor_read_index(source->indices, i) : i;
        float p[3], t[2] = {0};
        if (index >= positions->count || !cgltf_accessor_read_float(positions, index, p, 3) ||
            (uv && (index >= uv->count || !cgltf_accessor_read_float(uv, index, t, 2)))) {
            free(vertices);
            return false;
        }
        float *v = &vertices[i * 5];
        for (int j = 0; j < 3; j++)
            v[j] = p[0] * transform[j] + p[1] * transform[j + 4] + p[2] * transform[j + 8] + transform[j + 12];
        v[3] = tex ? tex->offset[0] + cosine * t[0] * tex->scale[0] - sine * t[1] * tex->scale[1] : t[0];
        v[4] = tex ? tex->offset[1] + sine * t[0] * tex->scale[0] + cosine * t[1] * tex->scale[1] : t[1];
    }

    glGenVertexArrays(1, &primitive.vao);
    glBindVertexArray(primitive.vao);
    glGenBuffers(1, &primitive.vertices);
    glBindBuffer(GL_ARRAY_BUFFER, primitive.vertices);
    glBufferData(GL_ARRAY_BUFFER, (GLsizeiptr)bytes, vertices, GL_STATIC_DRAW);
    free(vertices);
    glEnableVertexAttribArray(0);
    glEnableVertexAttribArray(1);
    glVertexAttribPointer(0, 3, GL_FLOAT, GL_FALSE, 5 * sizeof(float), NULL);
    glVertexAttribPointer(1, 2, GL_FLOAT, GL_FALSE, 5 * sizeof(float), (void *)(3 * sizeof(float)));
    model->primitives[model->count++] = primitive;
    return glGetError() == GL_NO_ERROR;
}

static bool upload_model(QuestControllerModel *model, const uint8_t *bytes, uint32_t size)
{
    const cgltf_options options = {.type = cgltf_file_type_glb};
    cgltf_data *data = NULL;
    if (cgltf_parse(&options, bytes, size, &data) != cgltf_result_success)
        return false;
    bool ready = false;
    const cgltf_scene *scene = data->scene ? data->scene : data->scenes;
    // Runtime models are self-contained. Do not follow external buffer or image paths.
    if (!data->scenes_count || data->buffers_count != 1 || data->buffers[0].uri ||
        data->textures_count > MAX_PRIMITIVES || cgltf_load_buffers(&options, data, NULL) != cgltf_result_success ||
        cgltf_validate(data) != cgltf_result_success)
        goto done;
    model->primitives = calloc(MAX_PRIMITIVES, sizeof *model->primitives);
    if (!model->primitives)
        goto done;
    if (data->textures_count) {
        model->textures = calloc(data->textures_count, sizeof *model->textures);
        if (!model->textures)
            goto done;
        model->texture_count = data->textures_count;
    }
    for (size_t i = 0; i < data->nodes_count; i++) {
        const cgltf_node *node = &data->nodes[i];
        if (!node->mesh)
            continue;
        const cgltf_node *root = node;
        while (root->parent)
            root = root->parent;
        size_t root_index = 0;
        while (root_index < scene->nodes_count && scene->nodes[root_index] != root)
            root_index++;
        if (root_index == scene->nodes_count)
            continue;
        float transform[16];
        cgltf_node_transform_world(node, transform);
        for (size_t p = 0; p < node->mesh->primitives_count; p++)
            if (model->count == MAX_PRIMITIVES || !upload_primitive(model, data, &node->mesh->primitives[p], transform))
                goto done;
    }
    ready = model->count > 0;
done:
    cgltf_free(data);
    if (!ready)
        destroy_model(model, true);
    return ready;
}

void quest_models_init(QuestModels *models, XrInstance instance, uint32_t extension_version)
{
    if (!extension_version)
        return;
    PFN_xrVoidFunction enumerate, properties, load;
    if (XR_FAILED(xrGetInstanceProcAddr(instance, "xrEnumerateRenderModelPathsFB", &enumerate)) ||
        XR_FAILED(xrGetInstanceProcAddr(instance, "xrGetRenderModelPropertiesFB", &properties)) ||
        XR_FAILED(xrGetInstanceProcAddr(instance, "xrLoadRenderModelFB", &load)) ||
        XR_FAILED(xrStringToPath(instance, "/model_fb/controller/left", &models->paths[0])) ||
        XR_FAILED(xrStringToPath(instance, "/model_fb/controller/right", &models->paths[1])))
        return;
    models->enumerate = (PFN_xrEnumerateRenderModelPathsFB)enumerate;
    models->properties = (PFN_xrGetRenderModelPropertiesFB)properties;
    models->load = (PFN_xrLoadRenderModelFB)load;
    if (extension_version >= 4)
        models->capabilities = XR_RENDER_MODEL_SUPPORTS_GLTF_2_0_SUBSET_1_BIT_FB |
            XR_RENDER_MODEL_SUPPORTS_GLTF_2_0_SUBSET_2_BIT_FB;
}

static void find_controllers(QuestModels *models, XrSession session)
{
    uint32_t count;
    if (models->enumerate(session, 0, &count, NULL) != XR_SUCCESS || !count)
        return;
    XrRenderModelPathInfoFB *paths = calloc(count, sizeof *paths);
    if (!paths)
        return;
    for (uint32_t i = 0; i < count; i++)
        paths[i].type = XR_TYPE_RENDER_MODEL_PATH_INFO_FB;
    if (models->enumerate(session, count, &count, paths) == XR_SUCCESS)
        for (uint32_t i = 0; i < count; i++)
            for (int hand = 0; hand < QUEST_HANDS; hand++)
                if (paths[i].path == models->paths[hand])
                    models->found[hand] = true;
    free(paths);
}

static void log_failure(QuestModels *models, int hand, const char *step, XrResult result)
{
    if (models->last_failure[hand] && !strcmp(models->last_failure[hand], step))
        return;
    models->last_failure[hand] = step;
    __android_log_print(ANDROID_LOG_WARN, TAG, "%s controller model: %s (%d)",
        hand ? "Right" : "Left", step, result);
}

void quest_models_update(QuestModels *models, XrSession session, XrTime time, const QuestHand hands[QUEST_HANDS])
{
    if (!models->load || time < models->next_check)
        return;
    models->next_check = time + MODEL_RECHECK_INTERVAL;
    if (!models->found[0] || !models->found[1])
        find_controllers(models, session);
    for (int i = 0; i < QUEST_HANDS; i++) {
        if (!hands[i].grip_valid)
            continue;
        if (!models->found[i]) {
            log_failure(models, i, "runtime path unavailable", XR_ERROR_PATH_UNSUPPORTED);
            continue;
        }
        QuestControllerModel *model = &models->controllers[i];
        XrRenderModelCapabilitiesRequestFB capabilities = {.type = XR_TYPE_RENDER_MODEL_CAPABILITIES_REQUEST_FB,
            .flags = models->capabilities};
        XrRenderModelPropertiesFB properties = {.type = XR_TYPE_RENDER_MODEL_PROPERTIES_FB,
            .next = models->capabilities ? &capabilities : NULL};
        XrResult result = models->properties(session, models->paths[i], &properties);
        if (result != XR_SUCCESS || !properties.modelKey) {
            log_failure(models, i, "properties unavailable", result);
            continue;
        }
        if (model->key == properties.modelKey) {
            if (model->count)
                models->last_failure[i] = NULL;
            continue;
        }

        XrRenderModelLoadInfoFB info = {.type = XR_TYPE_RENDER_MODEL_LOAD_INFO_FB, .modelKey = properties.modelKey};
        XrRenderModelBufferFB buffer = {.type = XR_TYPE_RENDER_MODEL_BUFFER_FB};
        result = models->load(session, &info, &buffer);
        if (result != XR_SUCCESS || !buffer.bufferCountOutput || buffer.bufferCountOutput > MAX_MODEL_BYTES) {
            log_failure(models, i, "model size unavailable or invalid", result);
            continue;
        }
        buffer.bufferCapacityInput = buffer.bufferCountOutput;
        buffer.buffer = malloc(buffer.bufferCapacityInput);
        if (!buffer.buffer)
            continue;
        result = models->load(session, &info, &buffer);
        if (result == XR_SUCCESS && buffer.bufferCountOutput && buffer.bufferCountOutput <= buffer.bufferCapacityInput) {
            destroy_model(model, true);
            const bool ready = upload_model(model, buffer.buffer, buffer.bufferCountOutput);
            model->key = properties.modelKey;
            models->last_failure[i] = NULL;
            __android_log_print(ready ? ANDROID_LOG_INFO : ANDROID_LOG_WARN, TAG,
                "%s controller model %.*s (%s)", ready ? "Loaded" : "Could not render",
                XR_MAX_RENDER_MODEL_NAME_SIZE_FB, properties.modelName, i ? "right" : "left");
        } else {
            log_failure(models, i, "model bytes unavailable or invalid", result);
        }
        free(buffer.buffer);
    }
}

void quest_models_destroy(QuestModels *models, bool current)
{
    for (int i = 0; i < QUEST_HANDS; i++)
        destroy_model(&models->controllers[i], current);
}

void quest_model_draw(const QuestControllerModel *model, GLint color, GLint style)
{
    for (int pass = 0; pass < 2; pass++) {
        if (pass == 1) {
            glEnable(GL_BLEND);
            glDepthMask(GL_FALSE);
        }
        for (size_t i = 0; i < model->count; i++) {
            const QuestModelPrimitive *primitive = &model->primitives[i];
            if ((primitive->alpha == cgltf_alpha_mode_blend) != (pass == 1))
                continue;
            float cutoff = primitive->alpha == cgltf_alpha_mode_mask ? primitive->cutoff : (pass ? -2 : -1);
            glUniform2f(style, primitive->texture != 0, cutoff);
            glUniform4fv(color, 1, primitive->color);
            glBindTexture(GL_TEXTURE_2D, primitive->texture);
            glBindVertexArray(primitive->vao);
            glDrawArrays(GL_TRIANGLES, 0, primitive->count);
        }
    }
    glDepthMask(GL_TRUE);
    glDisable(GL_BLEND);
}
