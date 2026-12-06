#ifndef ILOMILO_QUEST_INPUT_H
#define ILOMILO_QUEST_INPUT_H

#include <stdbool.h>
#include <stdint.h>
#include <openxr/openxr.h>

enum { QUEST_HANDS = 2, QUEST_AIM = 0, QUEST_GRIP = 1 };

typedef struct {
    XrPosef aim, grip;
    float trigger;
    uint32_t aim_valid, grip_valid;
} QuestHand;

typedef struct {
    XrActionSet set;
    XrAction poses[2], trigger;
    XrPath hands[QUEST_HANDS];
    XrSpace spaces[QUEST_HANDS][2];
} QuestInput;

bool quest_input_create(QuestInput *input, XrInstance instance, XrSession session, bool touch_plus);
void quest_input_destroy(QuestInput *input);
void quest_input_locate(const QuestInput *input, XrSession session, XrSpace local,
    XrTime time, QuestHand hands[QUEST_HANDS]);

#endif
