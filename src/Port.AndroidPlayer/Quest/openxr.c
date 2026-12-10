#include <EGL/egl.h>
#include <GLES3/gl3.h>
#include <android/log.h>
#include <jni.h>
#include <math.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

#define XR_USE_PLATFORM_ANDROID
#define XR_USE_GRAPHICS_API_OPENGL_ES
#include <openxr/openxr.h>
#include <openxr/openxr_platform.h>
#include "quest_input.h"
#include "quest_models.h"

#define TAG "IlomiloQuest"
#define EYE_COUNT 2
#define EYE_RENDER_SCALE 1.25f
#define XR_CHECK(call) xr_ok((call), #call)

typedef struct {
    XrSwapchain handle;
    XrSwapchainImageOpenGLESKHR *images;
    int32_t width, height;
    GLuint depth;
} Eye;

typedef struct {
    XrPosef head;
    float tan_x, tan_y;
    QuestHand hands[QUEST_HANDS];
    uint32_t focused;
    int32_t scene_width, scene_height;
    uint32_t recentered;
    QuestControls controls;
    uint32_t passthrough;
} SceneFrame;

typedef struct {
    XrPosef menu;
    uint32_t menu_texture, white_background;
    float width, height, crop[4];
    // 0 keeps the world opaque, 1 blends the scene alpha, 2 keeps only the floating UI.
    uint32_t background;
    // Scene opacity, used to fade the world in after a splash screen.
    float fade;
} QuestUi;

typedef struct {
    EGLDisplay display;
    EGLContext game_context, context;
    EGLSurface surface;
    XrInstance instance;
    XrSession session;
    XrSpace local, head_space;
    QuestInput input;
    QuestModels models;
    Eye eyes[EYE_COUNT];
    XrView views[EYE_COUNT];
    XrCompositionLayerProjectionView last_projection[EYE_COUNT];
    XrTime frame_time, recenter_time, draw_deadline;
    SceneFrame frame;
    int32_t scene_width, scene_height, max_width, max_height;
    int fps_limit;
    bool running, focused, frame_open, touch_plus, recenter_pending, display_refresh_extension;
    bool can_reuse_projection;
    XrPassthroughFB passthrough;
    XrPassthroughLayerFB passthrough_layer;
    PFN_xrCreatePassthroughFB passthrough_create;
    PFN_xrDestroyPassthroughFB passthrough_destroy;
    PFN_xrPassthroughStartFB passthrough_start;
    PFN_xrPassthroughPauseFB passthrough_stop;
    PFN_xrCreatePassthroughLayerFB passthrough_layer_create;
    PFN_xrDestroyPassthroughLayerFB passthrough_layer_destroy;
    PFN_xrPassthroughLayerPauseFB passthrough_layer_pause;
    PFN_xrPassthroughLayerResumeFB passthrough_layer_resume;
    bool passthrough_extension, passthrough_supported, passthrough_requested, passthrough_active;
    GLuint framebuffer, program, vao, vertices;
    GLint eye_rotation, eye_position, fov, center_rotation, center_fov, overlay, scene_alpha, scene_fade;
    GLint object_rotation, object_position, shift, scale, ray_opacity, ui_crop, model_color, model_style;
} Quest;

typedef struct {
    EGLDisplay display;
    EGLContext context;
    EGLSurface draw, read;
} Binding;

static Binding current_binding(void)
{
    return (Binding){eglGetCurrentDisplay(), eglGetCurrentContext(),
        eglGetCurrentSurface(EGL_DRAW), eglGetCurrentSurface(EGL_READ)};
}

static void restore_binding(Quest *quest, Binding binding)
{
    eglMakeCurrent(binding.display == EGL_NO_DISPLAY ? quest->display : binding.display,
        binding.draw, binding.read, binding.context);
}

static bool use_context(Quest *quest)
{
    if (eglMakeCurrent(quest->display, quest->surface, quest->surface, quest->context))
        return true;
    __android_log_print(ANDROID_LOG_ERROR, TAG, "eglMakeCurrent failed: %#x", eglGetError());
    return false;
}

static bool xr_ok(XrResult result, const char *operation)
{
    if (XR_SUCCEEDED(result))
        return true;
    __android_log_print(ANDROID_LOG_ERROR, TAG, "%s returned %d", operation, result);
    return false;
}

static GLuint compile_shader(GLenum type, const char *source)
{
    GLuint shader = glCreateShader(type);
    glShaderSource(shader, 1, &source, NULL);
    glCompileShader(shader);
    GLint success;
    glGetShaderiv(shader, GL_COMPILE_STATUS, &success);
    if (success)
        return shader;
    char log[1024];
    glGetShaderInfoLog(shader, sizeof log, NULL, log);
    __android_log_print(ANDROID_LOG_ERROR, TAG, "GL shader: %s", log);
    glDeleteShader(shader);
    return 0;
}

static bool create_renderer(Quest *quest)
{
    static const char vertex_source[] =
        "#version 300 es\n"
        "layout(location=0) in vec3 aPosition;\n"
        "layout(location=1) in vec2 aUv;\n"
        "uniform vec4 eyeRotation, objectRotation, fov;\n"
        "uniform vec3 eyePosition, objectPosition, shift, scale;\n"
        "uniform int overlay;\n"
        "out vec2 uv;\n"
        "vec3 rotate(vec4 q, vec3 p) { return p + 2.0 * cross(q.xyz, cross(q.xyz, p) + q.w*p); }\n"
        "void main() {\n"
        "  uv = aUv;\n"
        "  if (overlay == 0) { gl_Position = vec4(aPosition.xy, 0.0, 1.0); return; }\n"
        "  vec3 p;\n"
        "  if (overlay == 1) {\n"
        "    vec3 origin = objectPosition - eyePosition;\n"
        "    vec3 direction = rotate(objectRotation, vec3(0,0,-1));\n"
        "    vec3 side = cross(direction, origin);\n"
        "    side = length(side) > 0.00001 ? normalize(side) : rotate(objectRotation, vec3(1,0,0));\n"
        "    p = origin - direction * (aPosition.y*scale.z+shift.z) + side*aPosition.x*scale.x;\n"
        "  } else {\n"
        "    p = rotate(objectRotation, aPosition*scale+shift) + objectPosition - eyePosition;\n"
        "  }\n"
        "  p = rotate(vec4(-eyeRotation.xyz, eyeRotation.w), p);\n"
        "  gl_Position = vec4((2.0*p.x+(fov.y+fov.x)*p.z)/(fov.y-fov.x),\n"
        "                     (2.0*p.y+(fov.w+fov.z)*p.z)/(fov.w-fov.z), -p.z-0.02, -p.z);\n"
        "}\n";
    static const char fragment_source[] =
        "#version 300 es\n"
        "precision highp float;\n"
        "precision highp int;\n"
        "uniform vec4 eyeRotation, centerRotation, fov;\n"
        "uniform vec2 centerFov;\n"
        "uniform int overlay;\n"
        "uniform int sceneAlpha;\n"
        "uniform float sceneFade;\n"
        "uniform vec4 uiCrop;\n"
        "uniform vec4 modelColor;\n"
        "uniform vec2 modelStyle;\n"
        "uniform float rayOpacity;\n"
        "uniform sampler2D image;\n"
        "in vec2 uv;\n"
        "out vec4 color;\n"
        "vec3 rotate(vec4 q, vec3 p) { return p + 2.0 * cross(q.xyz, cross(q.xyz, p) + q.w*p); }\n"
        "vec3 linearize(vec3 v) { return mix(v/12.92, pow((v+0.055)/1.055, vec3(2.4)), step(vec3(0.04045), v)); }\n"
        "void main() {\n"
        "  if (overlay == 1 || overlay == 4) {\n"
        "    vec2 centered = uv * 2.0 - 1.0;\n"
        "    float alpha = overlay == 1\n"
        "      ? (1.0 - smoothstep(0.25, 1.0, abs(centered.x))) * smoothstep(0.0, 0.08, uv.y)\n"
        "      : 1.0 - smoothstep(0.65, 1.0, length(centered));\n"
        "    color = vec4(alpha * rayOpacity);\n"
        "    return;\n"
        "  }\n"
        "  if (overlay == 2) {\n"
        "    vec4 pixel = texture(image, uiCrop.xy + uv * uiCrop.zw);\n"
        "    if (pixel.a <= 0.0) discard;\n"
        "    color = vec4(linearize(clamp(pixel.rgb / pixel.a, 0.0, 1.0)) * pixel.a, pixel.a) * sceneFade;\n"
        "    return;\n"
        "  }\n"
        "  if (overlay == 3) {\n"
        "    vec4 pixel = modelColor * (modelStyle.x > 0.5 ? texture(image, uv) : vec4(1.0));\n"
        "    if (modelStyle.y >= 0.0 && pixel.a < modelStyle.y) discard;\n"
        "    float alpha = modelStyle.y == -2.0 ? pixel.a : 1.0;\n"
        "    color = vec4(pixel.rgb * alpha, alpha);\n"
        "    return;\n"
        "  }\n"
        "  vec3 ray = vec3(mix(fov.x, fov.y, uv.x), mix(fov.w, fov.z, uv.y), -1.0);\n"
        "  ray = rotate(centerRotation, rotate(eyeRotation, ray));\n"
        "  vec2 tc = vec2(0.5) + ray.xy * vec2(0.5, -0.5) / (-ray.z * centerFov);\n"
        "  vec4 pixel = texture(image, clamp(tc, 0.0, 1.0));\n"
        "  float alpha = sceneAlpha == 1 ? pixel.a : 1.0;\n"
        // The multisample resolve averages covered geometry with transparent black.
        "  vec3 rgb = clamp(pixel.rgb / max(alpha, 1.0 / 255.0), 0.0, 1.0);\n"
        "  color = mix(vec4(1.0), vec4(linearize(rgb) * alpha, alpha), sceneFade);\n"
        "}\n";
    GLuint vertex = compile_shader(GL_VERTEX_SHADER, vertex_source);
    GLuint fragment = compile_shader(GL_FRAGMENT_SHADER, fragment_source);
    quest->program = glCreateProgram();
    if (vertex && fragment) {
        glAttachShader(quest->program, vertex);
        glAttachShader(quest->program, fragment);
        glLinkProgram(quest->program);
    }
    glDeleteShader(vertex);
    glDeleteShader(fragment);
    GLint success;
    glGetProgramiv(quest->program, GL_LINK_STATUS, &success);
    if (!success) {
        char log[1024];
        glGetProgramInfoLog(quest->program, sizeof log, NULL, log);
        __android_log_print(ANDROID_LOG_ERROR, TAG, "GL link: %s", log);
        return false;
    }
    quest->eye_rotation = glGetUniformLocation(quest->program, "eyeRotation");
    quest->eye_position = glGetUniformLocation(quest->program, "eyePosition");
    quest->fov = glGetUniformLocation(quest->program, "fov");
    quest->center_rotation = glGetUniformLocation(quest->program, "centerRotation");
    quest->center_fov = glGetUniformLocation(quest->program, "centerFov");
    quest->overlay = glGetUniformLocation(quest->program, "overlay");
    quest->scene_alpha = glGetUniformLocation(quest->program, "sceneAlpha");
    quest->scene_fade = glGetUniformLocation(quest->program, "sceneFade");
    quest->object_rotation = glGetUniformLocation(quest->program, "objectRotation");
    quest->object_position = glGetUniformLocation(quest->program, "objectPosition");
    quest->shift = glGetUniformLocation(quest->program, "shift");
    quest->scale = glGetUniformLocation(quest->program, "scale");
    quest->ray_opacity = glGetUniformLocation(quest->program, "rayOpacity");
    quest->ui_crop = glGetUniformLocation(quest->program, "uiCrop");
    quest->model_color = glGetUniformLocation(quest->program, "modelColor");
    quest->model_style = glGetUniformLocation(quest->program, "modelStyle");

    const float quad[] = {
        -1,-1,0,0,1,  1,-1,0,1,1,  1,1,0,1,0,
        -1,-1,0,0,1,  1,1,0,1,0,  -1,1,0,0,0
    };
    glGenFramebuffers(1, &quest->framebuffer);
    for (int i = 0; i < EYE_COUNT; i++) {
        Eye *eye = &quest->eyes[i];
        glGenRenderbuffers(1, &eye->depth);
        glBindRenderbuffer(GL_RENDERBUFFER, eye->depth);
        glRenderbufferStorage(GL_RENDERBUFFER, GL_DEPTH_COMPONENT16, eye->width, eye->height);
    }
    glGenVertexArrays(1, &quest->vao);
    glBindVertexArray(quest->vao);
    glGenBuffers(1, &quest->vertices);
    glBindBuffer(GL_ARRAY_BUFFER, quest->vertices);
    glBufferData(GL_ARRAY_BUFFER, sizeof quad, quad, GL_STATIC_DRAW);
    glEnableVertexAttribArray(0);
    glEnableVertexAttribArray(1);
    glVertexAttribPointer(0, 3, GL_FLOAT, GL_FALSE, 5 * sizeof(float), NULL);
    glVertexAttribPointer(1, 2, GL_FLOAT, GL_FALSE, 5 * sizeof(float), (void *)(3 * sizeof(float)));
    return glGetError() == GL_NO_ERROR;
}

static bool create_context(Quest *quest, Binding game)
{
    quest->display = game.display;
    quest->game_context = game.context;
    EGLint config_id, count;
    if (!eglQueryContext(game.display, game.context, EGL_CONFIG_ID, &config_id))
        return false;
    const EGLint select[] = {EGL_CONFIG_ID, config_id, EGL_NONE};
    EGLConfig config;
    if (!eglChooseConfig(game.display, select, &config, 1, &count) || count != 1)
        return false;
    const EGLint attributes[] = {EGL_CONTEXT_CLIENT_VERSION, 3, EGL_NONE};
    quest->context = eglCreateContext(game.display, config, game.context, attributes);
    if (quest->context == EGL_NO_CONTEXT)
        return false;
    const EGLint pbuffer[] = {EGL_WIDTH, 1, EGL_HEIGHT, 1, EGL_NONE};
    EGLint surface_type = 0;
    eglGetConfigAttrib(game.display, config, EGL_SURFACE_TYPE, &surface_type);
    if (surface_type & EGL_PBUFFER_BIT)
        quest->surface = eglCreatePbufferSurface(game.display, config, pbuffer);
    return use_context(quest);
}

static bool create_instance(Quest *quest, JNIEnv *env, jobject activity, XrSystemId *system)
{
    JavaVM *vm;
    if ((*env)->GetJavaVM(env, &vm) != JNI_OK)
        return false;
    PFN_xrVoidFunction loader;
    if (!XR_CHECK(xrGetInstanceProcAddr(XR_NULL_HANDLE, "xrInitializeLoaderKHR", &loader)))
        return false;
    XrLoaderInitInfoAndroidKHR init = {
        .type = XR_TYPE_LOADER_INIT_INFO_ANDROID_KHR, .applicationVM = vm, .applicationContext = activity
    };
    if (!XR_CHECK(((PFN_xrInitializeLoaderKHR)loader)((const XrLoaderInitInfoBaseHeaderKHR *)&init)))
        return false;
    const char *extensions[6] = {XR_KHR_ANDROID_CREATE_INSTANCE_EXTENSION_NAME, XR_KHR_OPENGL_ES_ENABLE_EXTENSION_NAME};
    uint32_t count = 0, enabled = 2, render_model_version = 0;
    if (XR_SUCCEEDED(xrEnumerateInstanceExtensionProperties(NULL, 0, &count, NULL)) && count) {
        XrExtensionProperties *available = calloc(count, sizeof *available);
        if (available) {
            for (uint32_t i = 0; i < count; i++)
                available[i].type = XR_TYPE_EXTENSION_PROPERTIES;
            if (XR_SUCCEEDED(xrEnumerateInstanceExtensionProperties(NULL, count, &count, available)))
                for (uint32_t i = 0; i < count; i++) {
                    if (!strcmp(available[i].extensionName, XR_META_TOUCH_CONTROLLER_PLUS_EXTENSION_NAME))
                        quest->touch_plus = true;
                    if (!strcmp(available[i].extensionName, XR_FB_RENDER_MODEL_EXTENSION_NAME))
                        render_model_version = available[i].extensionVersion;
                    if (!strcmp(available[i].extensionName, XR_FB_DISPLAY_REFRESH_RATE_EXTENSION_NAME))
                        quest->display_refresh_extension = true;
                    // Revision 3 added the system capability flags needed to check for color passthrough.
                    if (!strcmp(available[i].extensionName, XR_FB_PASSTHROUGH_EXTENSION_NAME) &&
                            available[i].extensionVersion >= 3)
                        quest->passthrough_extension = true;
                }
            free(available);
        }
    }
    if (quest->touch_plus)
        extensions[enabled++] = XR_META_TOUCH_CONTROLLER_PLUS_EXTENSION_NAME;
    if (render_model_version)
        extensions[enabled++] = XR_FB_RENDER_MODEL_EXTENSION_NAME;
    if (quest->passthrough_extension)
        extensions[enabled++] = XR_FB_PASSTHROUGH_EXTENSION_NAME;
    if (quest->display_refresh_extension)
        extensions[enabled++] = XR_FB_DISPLAY_REFRESH_RATE_EXTENSION_NAME;
    XrInstanceCreateInfoAndroidKHR android = {
        .type = XR_TYPE_INSTANCE_CREATE_INFO_ANDROID_KHR, .applicationVM = vm, .applicationActivity = activity
    };
    XrInstanceCreateInfo info = {
        .type = XR_TYPE_INSTANCE_CREATE_INFO, .next = &android, .enabledExtensionCount = enabled,
        .enabledExtensionNames = extensions, .applicationInfo = {
            .applicationName = "ilomilo", .applicationVersion = 9, .apiVersion = XR_API_VERSION_1_0
        }
    };
    XrSystemGetInfo system_info = {.type = XR_TYPE_SYSTEM_GET_INFO, .formFactor = XR_FORM_FACTOR_HEAD_MOUNTED_DISPLAY};
    XrResult created = xrCreateInstance(&info, &quest->instance);
    if (created == XR_ERROR_API_VERSION_UNSUPPORTED) {
        info.applicationInfo.apiVersion = XR_MAKE_VERSION(1, 0, 53);
        created = xrCreateInstance(&info, &quest->instance);
    }
    if (!xr_ok(created, "xrCreateInstance") || !XR_CHECK(xrGetSystem(quest->instance, &system_info, system)))
        return false;
    quest_models_init(&quest->models, quest->instance, render_model_version);
    __android_log_print(ANDROID_LOG_INFO, TAG, "Runtime controller model support: %s",
        quest->models.load ? "XR_FB_render_model" : "unavailable");
    return true;
}

static bool load_proc(XrInstance instance, const char *name, PFN_xrVoidFunction *function)
{
    if (XR_SUCCEEDED(xrGetInstanceProcAddr(instance, name, function)) && *function)
        return true;
    __android_log_print(ANDROID_LOG_WARN, TAG, "OpenXR extension entry point %s is unavailable", name);
    return false;
}

static float display_rate_priority(float rate, int limit)
{
    if (!limit)
        return rate;
    if (fabsf(rate - limit) < 0.05f)
        return 1000.0f;
    float ratio = rate / limit;
    if (ratio > 1.0f && fabsf(ratio - roundf(ratio)) < 0.001f)
        return 900.0f - rate;
    return rate < limit ? 500.0f + rate : 250.0f - rate;
}

static void request_display_refresh_rate(Quest *quest, int limit)
{
    if (!quest->display_refresh_extension) {
        __android_log_print(ANDROID_LOG_INFO, TAG, "OpenXR display refresh selection unavailable; using the runtime default");
        return;
    }
    PFN_xrVoidFunction enumerate, request, get;
    if (!load_proc(quest->instance, "xrEnumerateDisplayRefreshRatesFB", &enumerate) ||
        !load_proc(quest->instance, "xrRequestDisplayRefreshRateFB", &request))
        return;
    float active;
    if (load_proc(quest->instance, "xrGetDisplayRefreshRateFB", &get) &&
        XR_CHECK(((PFN_xrGetDisplayRefreshRateFB)get)(quest->session, &active)))
        __android_log_print(ANDROID_LOG_INFO, TAG, "OpenXR initial display refresh: %.1f Hz", active);

    uint32_t count = 0;
    PFN_xrEnumerateDisplayRefreshRatesFB enumerate_rates = (PFN_xrEnumerateDisplayRefreshRatesFB)enumerate;
    if (!XR_CHECK(enumerate_rates(quest->session, 0, &count, NULL)) || !count)
        return;
    float *rates = calloc(count, sizeof *rates);
    if (!rates)
        return;
    if (XR_CHECK(enumerate_rates(quest->session, count, &count, rates))) {
        // For a cap, prefer the same display rate or an exact multiple so frames
        // repeat evenly. The unlocked setting uses Meta's full-resolution limit.
        for (;;) {
            uint32_t best = count;
            float priority = -1.0f;
            for (uint32_t i = 0; i < count; i++) {
                if (rates[i] <= 0.0f || rates[i] > 207.0f)
                    continue;
                float candidate = display_rate_priority(rates[i], limit);
                if (candidate > priority) {
                    best = i;
                    priority = candidate;
                }
            }
            if (best == count)
                break;
            float rate = rates[best];
            if (XR_CHECK(((PFN_xrRequestDisplayRefreshRateFB)request)(quest->session, rate))) {
                __android_log_print(ANDROID_LOG_INFO, TAG, "OpenXR requested display refresh: %.1f Hz", rate);
                free(rates);
                return;
            }
            rates[best] = 0.0f;
        }
    }
    free(rates);
    __android_log_print(ANDROID_LOG_WARN, TAG, "No OpenXR display refresh request succeeded; using the runtime default");
}

static void create_passthrough(Quest *quest, XrSystemId system)
{
    if (!quest->passthrough_extension)
        return;

    XrSystemPassthroughProperties2FB capabilities = {.type = XR_TYPE_SYSTEM_PASSTHROUGH_PROPERTIES2_FB};
    XrSystemProperties properties = {.type = XR_TYPE_SYSTEM_PROPERTIES, .next = &capabilities};
    if (!XR_CHECK(xrGetSystemProperties(quest->instance, system, &properties)))
        return;
    if (!(capabilities.capabilities & XR_PASSTHROUGH_CAPABILITY_COLOR_BIT_FB)) {
        __android_log_print(ANDROID_LOG_INFO, TAG, "Color passthrough is unavailable, using Full VR");
        return;
    }
    uint32_t blend_count = 0;
    bool alpha_blend_supported = false;
    if (XR_CHECK(xrEnumerateEnvironmentBlendModes(quest->instance, system,
            XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, 0, &blend_count, NULL)) && blend_count) {
        XrEnvironmentBlendMode *modes = calloc(blend_count, sizeof *modes);
        if (modes && XR_CHECK(xrEnumerateEnvironmentBlendModes(quest->instance, system,
                XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, blend_count, &blend_count, modes)))
            for (uint32_t i = 0; i < blend_count; i++)
                alpha_blend_supported |= modes[i] == XR_ENVIRONMENT_BLEND_MODE_ALPHA_BLEND;
        free(modes);
    }
    if (!alpha_blend_supported) {
        __android_log_print(ANDROID_LOG_WARN, TAG, "Mixed reality needs the alpha blend environment blend mode");
        return;
    }
    if (!load_proc(quest->instance, "xrCreatePassthroughFB", (PFN_xrVoidFunction *)&quest->passthrough_create) ||
        !load_proc(quest->instance, "xrDestroyPassthroughFB", (PFN_xrVoidFunction *)&quest->passthrough_destroy) ||
        !load_proc(quest->instance, "xrPassthroughStartFB", (PFN_xrVoidFunction *)&quest->passthrough_start) ||
        !load_proc(quest->instance, "xrPassthroughPauseFB", (PFN_xrVoidFunction *)&quest->passthrough_stop) ||
        !load_proc(quest->instance, "xrCreatePassthroughLayerFB", (PFN_xrVoidFunction *)&quest->passthrough_layer_create) ||
        !load_proc(quest->instance, "xrDestroyPassthroughLayerFB", (PFN_xrVoidFunction *)&quest->passthrough_layer_destroy) ||
        !load_proc(quest->instance, "xrPassthroughLayerResumeFB", (PFN_xrVoidFunction *)&quest->passthrough_layer_resume) ||
        !load_proc(quest->instance, "xrPassthroughLayerPauseFB", (PFN_xrVoidFunction *)&quest->passthrough_layer_pause))
        return;
    XrPassthroughCreateInfoFB info = {.type = XR_TYPE_PASSTHROUGH_CREATE_INFO_FB};
    if (!XR_CHECK(quest->passthrough_create(quest->session, &info, &quest->passthrough))) {
        __android_log_print(ANDROID_LOG_WARN, TAG, "Mixed reality could not create the passthrough feature");
        return;
    }
    if (!XR_CHECK(quest->passthrough_start(quest->passthrough))) {
        __android_log_print(ANDROID_LOG_WARN, TAG, "Mixed reality could not start the passthrough feature");
        return;
    }
    XrPassthroughLayerCreateInfoFB layer = {.type = XR_TYPE_PASSTHROUGH_LAYER_CREATE_INFO_FB,
        .passthrough = quest->passthrough, .purpose = XR_PASSTHROUGH_LAYER_PURPOSE_RECONSTRUCTION_FB};
    if (!XR_CHECK(quest->passthrough_layer_create(quest->session, &layer, &quest->passthrough_layer))) {
        __android_log_print(ANDROID_LOG_WARN, TAG, "Mixed reality could not create the passthrough layer");
        return;
    }
    quest->passthrough_supported = true;
    __android_log_print(ANDROID_LOG_INFO, TAG, "Mixed reality passthrough is available");
}

// The runtime keeps a layer resumed or paused until the next state change, so the requested
// mode is applied between frames instead of in the middle of the game's draw.
static void apply_passthrough(Quest *quest)
{
    const bool enabled = quest->passthrough_requested;
    if (enabled == quest->passthrough_active)
        return;
    const XrResult result = enabled ? quest->passthrough_layer_resume(quest->passthrough_layer)
        : quest->passthrough_layer_pause(quest->passthrough_layer);
    if (!xr_ok(result, enabled ? "xrPassthroughLayerResumeFB" : "xrPassthroughLayerPauseFB")) {
        quest->passthrough_requested = quest->passthrough_active;
        return;
    }
    quest->passthrough_active = enabled;
    __android_log_print(ANDROID_LOG_INFO, TAG, "Passthrough layer %s", enabled ? "resumed" : "paused");
}

__attribute__((visibility("default"))) int quest_set_passthrough(Quest *quest, int enabled)
{
    if (!quest || !quest->passthrough_supported || !quest->passthrough_layer)
        return 0;
    quest->passthrough_requested = enabled != 0;
    __android_log_print(ANDROID_LOG_INFO, TAG, "Passthrough %s requested", enabled ? "resume" : "pause");
    return 1;
}

static bool create_session(Quest *quest, XrSystemId system)
{
    PFN_xrVoidFunction requirements;
    if (!XR_CHECK(xrGetInstanceProcAddr(quest->instance, "xrGetOpenGLESGraphicsRequirementsKHR", &requirements)))
        return false;
    XrGraphicsRequirementsOpenGLESKHR graphic_limits = {.type = XR_TYPE_GRAPHICS_REQUIREMENTS_OPENGL_ES_KHR};
    if (!XR_CHECK(((PFN_xrGetOpenGLESGraphicsRequirementsKHR)requirements)(quest->instance, system, &graphic_limits)))
        return false;
    GLint major, minor;
    glGetIntegerv(GL_MAJOR_VERSION, &major);
    glGetIntegerv(GL_MINOR_VERSION, &minor);
    if (XR_MAKE_VERSION(major, minor, 0) < graphic_limits.minApiVersionSupported)
        return false;

    EGLint config_id, count;
    if (!eglQueryContext(quest->display, quest->context, EGL_CONFIG_ID, &config_id))
        return false;
    const EGLint select[] = {EGL_CONFIG_ID, config_id, EGL_NONE};
    XrGraphicsBindingOpenGLESAndroidKHR binding = {
        .type = XR_TYPE_GRAPHICS_BINDING_OPENGL_ES_ANDROID_KHR,
        .display = quest->display, .context = quest->context
    };
    if (!eglChooseConfig(quest->display, select, &binding.config, 1, &count) || count != 1)
        return false;
    XrSessionCreateInfo info = {.type = XR_TYPE_SESSION_CREATE_INFO, .next = &binding, .systemId = system};
    XrReferenceSpaceCreateInfo local = {
        .type = XR_TYPE_REFERENCE_SPACE_CREATE_INFO, .referenceSpaceType = XR_REFERENCE_SPACE_TYPE_LOCAL,
        .poseInReferenceSpace.orientation.w = 1.0f
    };
    if (!XR_CHECK(xrCreateSession(quest->instance, &info, &quest->session)) ||
        !XR_CHECK(xrCreateReferenceSpace(quest->session, &local, &quest->local)))
        return false;
    local.referenceSpaceType = XR_REFERENCE_SPACE_TYPE_VIEW;
    if (!XR_CHECK(xrCreateReferenceSpace(quest->session, &local, &quest->head_space)) ||
        !quest_input_create(&quest->input, quest->instance, quest->session, quest->touch_plus))
        return false;
    create_passthrough(quest, system);
    return true;
}

static int32_t limited_extent(float pixels, int32_t limit)
{
    return (int32_t)fminf(ceilf(pixels), (float)limit);
}

static bool create_swapchains(Quest *quest, XrSystemId system)
{
    XrViewConfigurationView views[EYE_COUNT] = {
        {.type = XR_TYPE_VIEW_CONFIGURATION_VIEW}, {.type = XR_TYPE_VIEW_CONFIGURATION_VIEW}
    };
    uint32_t count;
    if (!XR_CHECK(xrEnumerateViewConfigurationViews(quest->instance, system,
            XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, EYE_COUNT, &count, views)) || count != EYE_COUNT)
        return false;
    GLint texture_limit, depth_limit, viewport_limit[2];
    glGetIntegerv(GL_MAX_TEXTURE_SIZE, &texture_limit);
    glGetIntegerv(GL_MAX_RENDERBUFFER_SIZE, &depth_limit);
    glGetIntegerv(GL_MAX_VIEWPORT_DIMS, viewport_limit);
    quest->max_width = (int32_t)fminf((float)viewport_limit[0], fminf((float)texture_limit, (float)depth_limit));
    quest->max_height = (int32_t)fminf((float)viewport_limit[1], fminf((float)texture_limit, (float)depth_limit));
    if (quest->max_width < 1 || quest->max_height < 1)
        return false;
    if (!XR_CHECK(xrEnumerateSwapchainFormats(quest->session, 0, &count, NULL)) || !count)
        return false;
    int64_t *formats = calloc(count, sizeof *formats);
    if (!formats)
        return false;
    bool success = XR_CHECK(xrEnumerateSwapchainFormats(quest->session, count, &count, formats));
    int64_t format = 0;
    if (success) {
        for (uint32_t i = 0; i < count; i++) {
            if (formats[i] == GL_SRGB8_ALPHA8) {
                format = GL_SRGB8_ALPHA8;
                break;
            }
            if (formats[i] == GL_RGBA8)
                format = GL_RGBA8;
        }
    }
    free(formats);
    if (!format)
        return false;
    for (int i = 0; i < EYE_COUNT; i++) {
        Eye *eye = &quest->eyes[i];
        float max_width = fminf((float)views[i].maxImageRectWidth, (float)quest->max_width);
        float max_height = fminf((float)views[i].maxImageRectHeight, (float)quest->max_height);
        eye->width = limited_extent(views[i].recommendedImageRectWidth * EYE_RENDER_SCALE, (int32_t)max_width);
        eye->height = limited_extent(views[i].recommendedImageRectHeight * EYE_RENDER_SCALE, (int32_t)max_height);
        XrSwapchainCreateInfo swap = {
            .type = XR_TYPE_SWAPCHAIN_CREATE_INFO, .format = format,
            .usageFlags = XR_SWAPCHAIN_USAGE_COLOR_ATTACHMENT_BIT,
            .sampleCount = 1, .width = eye->width, .height = eye->height,
            .faceCount = 1, .arraySize = 1, .mipCount = 1
        };
        if (!XR_CHECK(xrCreateSwapchain(quest->session, &swap, &eye->handle)) ||
            !XR_CHECK(xrEnumerateSwapchainImages(eye->handle, 0, &count, NULL)) || !count)
            return false;
        eye->images = calloc(count, sizeof *eye->images);
        if (!eye->images)
            return false;
        for (uint32_t j = 0; j < count; j++)
            eye->images[j].type = XR_TYPE_SWAPCHAIN_IMAGE_OPENGL_ES_KHR;
        if (!XR_CHECK(xrEnumerateSwapchainImages(eye->handle, count, &count,
                (XrSwapchainImageBaseHeader *)eye->images)))
            return false;
    }
    return true;
}

__attribute__((visibility("default"))) void quest_destroy(Quest *quest)
{
    if (!quest)
        return;
    Binding saved = current_binding();
    bool current = quest->context != EGL_NO_CONTEXT && use_context(quest);
    quest_models_destroy(&quest->models, current);
    if (current) {
        glDeleteFramebuffers(1, &quest->framebuffer);
        glDeleteVertexArrays(1, &quest->vao);
        glDeleteBuffers(1, &quest->vertices);
        glDeleteProgram(quest->program);
    }
    for (int i = 0; i < EYE_COUNT; i++) {
        if (current)
            glDeleteRenderbuffers(1, &quest->eyes[i].depth);
        if (quest->eyes[i].handle)
            xrDestroySwapchain(quest->eyes[i].handle);
        free(quest->eyes[i].images);
    }
    quest_input_destroy(&quest->input);
    if (quest->passthrough_layer && quest->passthrough_layer_destroy)
        quest->passthrough_layer_destroy(quest->passthrough_layer);
    if (quest->passthrough && quest->passthrough_stop)
        quest->passthrough_stop(quest->passthrough);
    if (quest->passthrough && quest->passthrough_destroy)
        quest->passthrough_destroy(quest->passthrough);
    if (quest->head_space)
        xrDestroySpace(quest->head_space);
    if (quest->local)
        xrDestroySpace(quest->local);
    if (quest->session)
        xrDestroySession(quest->session);
    if (quest->input.set)
        xrDestroyActionSet(quest->input.set);
    if (quest->instance)
        xrDestroyInstance(quest->instance);
    if (current)
        restore_binding(quest, saved);
    if (quest->context != EGL_NO_CONTEXT)
        eglDestroyContext(quest->display, quest->context);
    if (quest->surface != EGL_NO_SURFACE)
        eglDestroySurface(quest->display, quest->surface);
    free(quest);
}

__attribute__((visibility("default"))) Quest *quest_create(JNIEnv *env, jobject activity)
{
    Binding game = current_binding();
    if (game.context == EGL_NO_CONTEXT)
        return NULL;
    Quest *quest = calloc(1, sizeof *quest);
    if (!quest)
        return NULL;
    XrSystemId system;
    bool ok = create_instance(quest, env, activity, &system) &&
        create_context(quest, game) && create_session(quest, system) &&
        create_swapchains(quest, system) && create_renderer(quest);
    if (quest->display != EGL_NO_DISPLAY)
        restore_binding(quest, game);
    if (!ok) {
        __android_log_print(ANDROID_LOG_ERROR, TAG, "OpenXR setup failed");
        quest_destroy(quest);
        return NULL;
    }
    __android_log_print(ANDROID_LOG_INFO, TAG, "OpenXR targets: left %dx%d, right %dx%d",
        quest->eyes[0].width, quest->eyes[0].height, quest->eyes[1].width, quest->eyes[1].height);
    return quest;
}

static bool poll_events(Quest *quest)
{
    for (;;) {
        XrEventDataBuffer event = {.type = XR_TYPE_EVENT_DATA_BUFFER};
        XrResult result = xrPollEvent(quest->instance, &event);
        if (result == XR_EVENT_UNAVAILABLE)
            return true;
        if (!xr_ok(result, "xrPollEvent"))
            return false;
        if (event.type == XR_TYPE_EVENT_DATA_INSTANCE_LOSS_PENDING)
            return false;
        if (event.type == XR_TYPE_EVENT_DATA_DISPLAY_REFRESH_RATE_CHANGED_FB) {
            const XrEventDataDisplayRefreshRateChangedFB *change =
                (const XrEventDataDisplayRefreshRateChangedFB *)&event;
            __android_log_print(ANDROID_LOG_INFO, TAG, "OpenXR display refresh changed: %.1f to %.1f Hz",
                change->fromDisplayRefreshRate, change->toDisplayRefreshRate);
            continue;
        }
        if (event.type == XR_TYPE_EVENT_DATA_REFERENCE_SPACE_CHANGE_PENDING) {
            const XrEventDataReferenceSpaceChangePending *change =
                (const XrEventDataReferenceSpaceChangePending *)&event;
            if (change->session == quest->session && change->referenceSpaceType == XR_REFERENCE_SPACE_TYPE_LOCAL) {
                quest->recenter_time = change->changeTime;
                quest->recenter_pending = true;
            }
            continue;
        }
        if (event.type != XR_TYPE_EVENT_DATA_SESSION_STATE_CHANGED)
            continue;
        const XrEventDataSessionStateChanged *change = (const XrEventDataSessionStateChanged *)&event;
        quest->focused = change->state == XR_SESSION_STATE_FOCUSED;
        switch (change->state) {
        case XR_SESSION_STATE_READY: {
            XrSessionBeginInfo begin = {.type = XR_TYPE_SESSION_BEGIN_INFO,
                .primaryViewConfigurationType = XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO};
            if (!XR_CHECK(xrBeginSession(quest->session, &begin)))
                return false;
            quest->running = true;
            quest->fps_limit = -1;
            quest->can_reuse_projection = false;
            break;
        }
        case XR_SESSION_STATE_STOPPING:
            quest->running = false;
            // A resumed layer must not outlive the running session.
            if (quest->passthrough_layer && quest->passthrough_active) {
                if (XR_CHECK(quest->passthrough_layer_pause(quest->passthrough_layer)))
                    quest->passthrough_active = false;
            }
            if (!XR_CHECK(xrEndSession(quest->session)))
                return false;
            break;
        case XR_SESSION_STATE_EXITING:
        case XR_SESSION_STATE_LOSS_PENDING:
            return false;
        default:
            break;
        }
    }
}

static bool end_frame(Quest *quest, const XrCompositionLayerProjection *layer)
{
    const XrCompositionLayerBaseHeader *layers[2];
    XrCompositionLayerPassthroughFB underlay;
    uint32_t count = 0;
    if (quest->passthrough_active) {
        // The runtime rejects a passthrough layer that carries a reference space.
        underlay = (XrCompositionLayerPassthroughFB){.type = XR_TYPE_COMPOSITION_LAYER_PASSTHROUGH_FB,
            .layerHandle = quest->passthrough_layer};
        layers[count++] = (const XrCompositionLayerBaseHeader *)&underlay;
    }
    if (layer)
        layers[count++] = (const XrCompositionLayerBaseHeader *)layer;
    XrFrameEndInfo end = {.type = XR_TYPE_FRAME_END_INFO, .displayTime = quest->frame_time,
        .environmentBlendMode = quest->passthrough_active ? XR_ENVIRONMENT_BLEND_MODE_ALPHA_BLEND
            : XR_ENVIRONMENT_BLEND_MODE_OPAQUE, .layerCount = count, .layers = count ? layers : NULL};
    quest->frame_open = false;
    return XR_CHECK(xrEndFrame(quest->session, &end));
}

static bool submit_projection(Quest *quest, const XrCompositionLayerProjectionView *views)
{
    XrCompositionLayerProjection layer = {.type = XR_TYPE_COMPOSITION_LAYER_PROJECTION,
        .layerFlags = quest->passthrough_active ? XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT : 0,
        .space = quest->local, .viewCount = EYE_COUNT, .views = views};
    return end_frame(quest, &layer);
}

static bool should_draw(Quest *quest, XrDuration display_period)
{
    if (!quest->fps_limit)
        return true;
    XrDuration period = 1000000000LL / quest->fps_limit;
    XrDuration tolerance = (display_period < period ? display_period : period) / 4;
    XrTime now = quest->frame_time;
    if (quest->can_reuse_projection && now + tolerance < quest->draw_deadline)
        return false;
    if (!quest->draw_deadline || now >= quest->draw_deadline + period)
        quest->draw_deadline = now;
    quest->draw_deadline += period;
    return true;
}

__attribute__((visibility("default"))) int quest_begin(Quest *quest, SceneFrame *output, int fps_limit)
{
    *output = (SceneFrame){0};
    if (eglGetCurrentContext() != quest->game_context)
        return -2;
    if (quest->frame_open && !end_frame(quest, NULL))
        return -1;
    if (!poll_events(quest))
        return -1;
    output->focused = quest->focused;
    if (!quest->running)
        return 0;
    if (fps_limit != quest->fps_limit) {
        quest->fps_limit = fps_limit;
        quest->draw_deadline = 0;
        request_display_refresh_rate(quest, fps_limit);
    }
    bool old_passthrough = quest->passthrough_active;
    apply_passthrough(quest);
    if (old_passthrough != quest->passthrough_active) {
        quest->can_reuse_projection = false;
        quest->draw_deadline = 0;
    }
    XrFrameWaitInfo wait = {.type = XR_TYPE_FRAME_WAIT_INFO};
    XrFrameState frame = {.type = XR_TYPE_FRAME_STATE};
    XrFrameBeginInfo begin = {.type = XR_TYPE_FRAME_BEGIN_INFO};
    if (!XR_CHECK(xrWaitFrame(quest->session, &wait, &frame)) ||
        !XR_CHECK(xrBeginFrame(quest->session, &begin)))
        return -1;
    quest->frame_time = frame.predictedDisplayTime;
    quest->frame_open = true;
    if (!frame.shouldRender)
        return end_frame(quest, NULL) ? 0 : -1;
    // While the next game frame is pending, let OpenXR reproject the last
    // stereo frame from the poses used to render its swapchain images.
    if (!should_draw(quest, frame.predictedDisplayPeriod))
        return submit_projection(quest, quest->last_projection) ? 2 : -1;

    XrViewLocateInfo locate = {.type = XR_TYPE_VIEW_LOCATE_INFO,
        .viewConfigurationType = XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO,
        .displayTime = quest->frame_time, .space = quest->local};
    XrViewState state = {.type = XR_TYPE_VIEW_STATE};
    uint32_t count;
    const XrViewStateFlags valid = XR_VIEW_STATE_ORIENTATION_VALID_BIT | XR_VIEW_STATE_POSITION_VALID_BIT;
    for (int i = 0; i < EYE_COUNT; i++)
        quest->views[i] = (XrView){.type = XR_TYPE_VIEW};
    if (!XR_CHECK(xrLocateViews(quest->session, &locate, &state, EYE_COUNT, &count, quest->views))) {
        end_frame(quest, NULL);
        return -1;
    }
    if (count != EYE_COUNT || (state.viewStateFlags & valid) != valid)
        return end_frame(quest, NULL) ? 0 : -1;
    XrSpaceLocation head = {.type = XR_TYPE_SPACE_LOCATION};
    const XrSpaceLocationFlags pose_valid = XR_SPACE_LOCATION_POSITION_VALID_BIT |
        XR_SPACE_LOCATION_ORIENTATION_VALID_BIT;
    if (!XR_CHECK(xrLocateSpace(quest->head_space, quest->local, quest->frame_time, &head))) {
        end_frame(quest, NULL);
        return -1;
    }
    if ((head.locationFlags & pose_valid) != pose_valid)
        return end_frame(quest, NULL) ? 0 : -1;
    SceneFrame *scene = &quest->frame;
    *scene = (SceneFrame){.head = head.pose, .focused = quest->focused,
        .passthrough = (quest->passthrough_supported ? 1u : 0u) | (quest->passthrough_active ? 2u : 0u)};
    float density_x = 0, density_y = 0;
    for (int i = 0; i < EYE_COUNT; i++) {
        const XrFovf fov = quest->views[i].fov;
        const float left = tanf(fov.angleLeft), right = tanf(fov.angleRight);
        const float down = tanf(fov.angleDown), up = tanf(fov.angleUp);
        if (!isfinite(right - left) || !isfinite(up - down) || right <= left || up <= down)
            return end_frame(quest, NULL) ? 0 : -1;
        scene->tan_x = fmaxf(scene->tan_x, fmaxf(fabsf(left), fabsf(right)));
        scene->tan_y = fmaxf(scene->tan_y, fmaxf(fabsf(down), fabsf(up)));
        density_x = fmaxf(density_x, quest->eyes[i].width / (right - left));
        density_y = fmaxf(density_y, quest->eyes[i].height / (up - down));
    }
    // Source overscan allows for the minor orientation differences between the view poses.
    scene->tan_x *= 1.04f;
    scene->tan_y *= 1.04f;
    // Each eye samples a crop of the shared scene. Size the full source by its
    // projection span, so the cropped region retains the eye buffer's pixel density.
    int32_t width = limited_extent(ceilf(2 * scene->tan_x * density_x / 16) * 16, quest->max_width);
    int32_t height = limited_extent(ceilf(2 * scene->tan_y * density_y / 16) * 16, quest->max_height);
    if (width > quest->scene_width)
        quest->scene_width = width;
    if (height > quest->scene_height)
        quest->scene_height = height;
    scene->scene_width = quest->scene_width;
    scene->scene_height = quest->scene_height;
    // Re-anchor only after the tracked poses are expressed in the new LOCAL space.
    scene->recentered = quest->recenter_pending && quest->frame_time >= quest->recenter_time;
    if (scene->recentered)
        quest->recenter_pending = false;
    if (quest->focused)
        quest_input_locate(&quest->input, quest->session, quest->local, quest->frame_time, scene->hands, &scene->controls);
    *output = *scene;
    return 1;
}

static void place_object(Quest *quest, XrPosef pose, XrVector3f offset, XrVector3f size)
{
    const XrQuaternionf q = pose.orientation;
    const XrVector3f p = pose.position;
    glUniform4f(quest->object_rotation, q.x, q.y, q.z, q.w);
    glUniform3f(quest->object_position, p.x, p.y, p.z);
    glUniform3f(quest->shift, offset.x, offset.y, offset.z);
    glUniform3f(quest->scale, size.x, size.y, size.z);
}

static void draw_controller(Quest *quest, const QuestHand *hand, int side)
{
    const QuestControllerModel *model = &quest->models.controllers[side];
    if (hand->grip_valid && model->count) {
        glUniform1i(quest->overlay, 3);
        place_object(quest, hand->grip, (XrVector3f){0}, (XrVector3f){1, 1, 1});
        quest_model_draw(model, quest->model_color, quest->model_style);
        glBindVertexArray(quest->vao);
    }
}

static void draw_pointer(Quest *quest, const QuestHand *hand, float distance)
{
    if (!hand->aim_valid || distance <= 0.08f)
        return;
    const bool pressed = hand->trigger >= 0.55f;
    const float start = 0.05f;
    glUniform1i(quest->overlay, 1);
    glUniform1f(quest->ray_opacity, pressed ? 0.65f : 0.38f);
    place_object(quest, hand->aim, (XrVector3f){0, 0, -(distance + start) * 0.5f},
        (XrVector3f){0.0015f, 0, (distance - start) * 0.5f});
    glDrawArrays(GL_TRIANGLES, 0, 6);
    if (distance < 5.9f) {
        glUniform1i(quest->overlay, 4);
        glUniform1f(quest->ray_opacity, pressed ? 0.9f : 0.65f);
        place_object(quest, hand->aim, (XrVector3f){0, 0, -distance}, (XrVector3f){0.0045f, 0.0045f, 1});
        glDrawArrays(GL_TRIANGLES, 0, 6);
    }
}

static void draw_ui(Quest *quest, const QuestUi *ui, XrPosef pose, GLuint texture)
{
    if (!texture)
        return;
    glBindTexture(GL_TEXTURE_2D, texture);
    place_object(quest, pose, (XrVector3f){0}, (XrVector3f){ui->width * 0.5f, ui->height * 0.5f, 1});
    glDrawArrays(GL_TRIANGLES, 0, 6);
}

static bool render_eye(Quest *quest, int eye_number, GLuint texture, const QuestUi *ui,
    const float ray_lengths[QUEST_HANDS])
{
    Eye *eye = &quest->eyes[eye_number];
    const XrView *view = &quest->views[eye_number];
    XrSwapchainImageAcquireInfo acquire = {.type = XR_TYPE_SWAPCHAIN_IMAGE_ACQUIRE_INFO};
    XrSwapchainImageWaitInfo wait = {.type = XR_TYPE_SWAPCHAIN_IMAGE_WAIT_INFO, .timeout = XR_INFINITE_DURATION};
    XrSwapchainImageReleaseInfo release = {.type = XR_TYPE_SWAPCHAIN_IMAGE_RELEASE_INFO};
    uint32_t index;
    if (!XR_CHECK(xrAcquireSwapchainImage(eye->handle, &acquire, &index)) ||
        !XR_CHECK(xrWaitSwapchainImage(eye->handle, &wait)))
        return false;
    glBindFramebuffer(GL_FRAMEBUFFER, quest->framebuffer);
    glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, eye->images[index].image, 0);
    glFramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, eye->depth);
    bool complete = glCheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE;
    if (!complete)
        __android_log_print(ANDROID_LOG_ERROR, TAG, "Eye %d framebuffer is incomplete", eye_number);
    if (complete) {
        glViewport(0, 0, eye->width, eye->height);
        glClearDepthf(1.0f);
        glClear(GL_DEPTH_BUFFER_BIT);
        const XrQuaternionf q = view->pose.orientation;
        const XrQuaternionf head = quest->frame.head.orientation;
        const XrVector3f p = view->pose.position;
        glUseProgram(quest->program);
        glUniform4f(quest->eye_rotation, q.x, q.y, q.z, q.w);
        glUniform3f(quest->eye_position, p.x, p.y, p.z);
        glUniform4f(quest->fov, tanf(view->fov.angleLeft), tanf(view->fov.angleRight),
            tanf(view->fov.angleDown), tanf(view->fov.angleUp));
        glUniform4f(quest->center_rotation, -head.x, -head.y, -head.z, head.w);
        glUniform2f(quest->center_fov, quest->frame.tan_x, quest->frame.tan_y);
        glBindVertexArray(quest->vao);
        glDisable(GL_DEPTH_TEST);
        if (ui->white_background || ui->background == 2) {
            const float surround = ui->white_background ? 1.0f : 0.0f;
            glClearColor(surround, surround, surround, surround);
            glClear(GL_COLOR_BUFFER_BIT);
        } else {
            glBindTexture(GL_TEXTURE_2D, texture);
            glUniform1i(quest->overlay, 0);
            glUniform1i(quest->scene_alpha, ui->background == 1);
            glUniform1f(quest->scene_fade, ui->fade);
            glDrawArrays(GL_TRIANGLES, 0, 6);
        }
        glUniform1f(quest->scene_fade, ui->fade < 1.0f ? 1.0f - ui->fade : 1.0f);
        glEnable(GL_BLEND);
        glBlendFunc(GL_ONE, GL_ONE_MINUS_SRC_ALPHA);
        glUniform1i(quest->overlay, 2);
        glUniform4fv(quest->ui_crop, 1, ui->crop);
        draw_ui(quest, ui, ui->menu, ui->menu_texture);
        glDisable(GL_BLEND);
        glEnable(GL_DEPTH_TEST);
        for (int i = 0; i < QUEST_HANDS; i++)
            draw_controller(quest, &quest->frame.hands[i], i);
        glEnable(GL_BLEND);
        glDepthMask(GL_FALSE);
        for (int i = 0; i < QUEST_HANDS; i++)
            draw_pointer(quest, &quest->frame.hands[i], ray_lengths[i]);
        glDepthMask(GL_TRUE);
        glDisable(GL_BLEND);
        glFlush();
    }
    return XR_CHECK(xrReleaseSwapchainImage(eye->handle, &release)) && complete;
}

__attribute__((visibility("default"))) int quest_submit(Quest *quest, GLuint texture, const QuestUi *ui,
    float left_ray, float right_ray)
{
    if (!quest->frame_open)
        return 0;
    if (!texture)
        return end_frame(quest, NULL) ? 0 : -1;
    Binding saved = current_binding();
    if (saved.context != quest->game_context)
        return -2;
    GLsync scene_ready = glFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
    glFlush();
    if (!scene_ready || !use_context(quest)) {
        if (scene_ready)
            glDeleteSync(scene_ready);
        end_frame(quest, NULL);
        return -1;
    }
    glWaitSync(scene_ready, 0, GL_TIMEOUT_IGNORED);
    glDeleteSync(scene_ready);
    quest_models_update(&quest->models, quest->session, quest->frame_time, quest->frame.hands);
    const float ray_lengths[] = {left_ray, right_ray};
    XrCompositionLayerProjectionView projections[EYE_COUNT];
    bool complete = true;
    for (int i = 0; i < EYE_COUNT; i++) {
        if (!render_eye(quest, i, texture, ui, ray_lengths)) {
            complete = false;
            break;
        }
        projections[i] = (XrCompositionLayerProjectionView){.type = XR_TYPE_COMPOSITION_LAYER_PROJECTION_VIEW,
            .pose = quest->views[i].pose, .fov = quest->views[i].fov, .subImage = {
                .swapchain = quest->eyes[i].handle,
                .imageRect.extent = {quest->eyes[i].width, quest->eyes[i].height}
            }};
    }
    bool ended = complete ? submit_projection(quest, projections) : end_frame(quest, NULL);
    // Prevent the game from overwriting the shared scene texture while the XR context reads it.
    GLsync scene_read = glFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
    glFlush();
    restore_binding(quest, saved);
    if (scene_read) {
        glWaitSync(scene_read, 0, GL_TIMEOUT_IGNORED);
        glDeleteSync(scene_read);
    }
    if (ended && complete) {
        memcpy(quest->last_projection, projections, sizeof projections);
        quest->can_reuse_projection = true;
        return 1;
    }
    __android_log_print(ANDROID_LOG_ERROR, TAG, "Submit failed: ended %d, eyes %d, fence %d",
        ended, complete, scene_read != NULL);
    return -1;
}
