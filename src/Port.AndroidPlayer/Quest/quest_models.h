#ifndef ILOMILO_QUEST_MODELS_H
#define ILOMILO_QUEST_MODELS_H

#include <GLES3/gl3.h>
#include <stddef.h>
#include "quest_input.h"

typedef struct QuestModelPrimitive QuestModelPrimitive;

typedef struct {
    XrRenderModelKeyFB key;
    QuestModelPrimitive *primitives;
    size_t count;
    GLuint *textures;
    size_t texture_count;
} QuestControllerModel;

typedef struct {
    PFN_xrEnumerateRenderModelPathsFB enumerate;
    PFN_xrGetRenderModelPropertiesFB properties;
    PFN_xrLoadRenderModelFB load;
    XrPath paths[QUEST_HANDS];
    bool found[QUEST_HANDS];
    const char *last_failure[QUEST_HANDS];
    QuestControllerModel controllers[QUEST_HANDS];
    XrTime next_check;
    XrRenderModelFlagsFB capabilities;
} QuestModels;

void quest_models_init(QuestModels *models, XrInstance instance, uint32_t extension_version);
void quest_models_update(QuestModels *models, XrSession session, XrTime time, const QuestHand hands[QUEST_HANDS]);
void quest_models_destroy(QuestModels *models, bool current);
void quest_model_draw(const QuestControllerModel *model, GLint color, GLint style);

#endif
