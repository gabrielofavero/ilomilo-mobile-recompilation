#include "quest_input.h"
#include <android/log.h>
#include <stdio.h>
#include <string.h>

static bool input_ok(XrResult result)
{
    if (XR_SUCCEEDED(result))
        return true;
    __android_log_print(ANDROID_LOG_ERROR, "IlomiloQuest", "OpenXR controller setup returned %d", result);
    return false;
}

static bool create_action(QuestInput *input, XrActionType type, const char *name,
    const char *label, XrAction *action)
{
    XrActionCreateInfo info = {.type = XR_TYPE_ACTION_CREATE_INFO, .actionType = type,
        .countSubactionPaths = QUEST_HANDS, .subactionPaths = input->hands};
    snprintf(info.actionName, sizeof info.actionName, "%s", name);
    snprintf(info.localizedActionName, sizeof info.localizedActionName, "%s", label);
    return input_ok(xrCreateAction(input->set, &info, action));
}

static bool suggest_touch(const QuestInput *input, XrInstance instance, const char *profile)
{
    XrActionSuggestedBinding bindings[QUEST_HANDS * 3];
    const char *hand_names[] = {"left", "right"};
    const char *components[] = {"aim/pose", "grip/pose", "trigger/value"};
    const XrAction actions[] = {input->poses[QUEST_AIM], input->poses[QUEST_GRIP], input->trigger};
    for (int hand = 0; hand < QUEST_HANDS; hand++)
        for (int component = 0; component < 3; component++) {
            char path[XR_MAX_PATH_LENGTH];
            snprintf(path, sizeof path, "/user/hand/%s/input/%s", hand_names[hand], components[component]);
            XrActionSuggestedBinding *binding = &bindings[hand * 3 + component];
            binding->action = actions[component];
            if (!input_ok(xrStringToPath(instance, path, &binding->binding)))
                return false;
        }
    XrInteractionProfileSuggestedBinding info = {.type = XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING,
        .countSuggestedBindings = QUEST_HANDS * 3, .suggestedBindings = bindings};
    return input_ok(xrStringToPath(instance, profile, &info.interactionProfile)) &&
        input_ok(xrSuggestInteractionProfileBindings(instance, &info));
}

bool quest_input_create(QuestInput *input, XrInstance instance, XrSession session, bool touch_plus)
{
    XrActionSetCreateInfo set = {.type = XR_TYPE_ACTION_SET_CREATE_INFO,
        .actionSetName = "ilomilo", .localizedActionSetName = "ilomilo"};
    if (!input_ok(xrCreateActionSet(instance, &set, &input->set)) ||
        !input_ok(xrStringToPath(instance, "/user/hand/left", &input->hands[0])) ||
        !input_ok(xrStringToPath(instance, "/user/hand/right", &input->hands[1])) ||
        !create_action(input, XR_ACTION_TYPE_POSE_INPUT, "aim", "Pointer", &input->poses[QUEST_AIM]) ||
        !create_action(input, XR_ACTION_TYPE_POSE_INPUT, "grip", "Controller", &input->poses[QUEST_GRIP]) ||
        !create_action(input, XR_ACTION_TYPE_FLOAT_INPUT, "trigger", "Select", &input->trigger) ||
        !suggest_touch(input, instance, "/interaction_profiles/oculus/touch_controller"))
        return false;
    if (touch_plus)
        suggest_touch(input, instance, "/interaction_profiles/meta/touch_controller_plus");

    for (int hand = 0; hand < QUEST_HANDS; hand++)
        for (int pose = 0; pose < 2; pose++) {
            XrActionSpaceCreateInfo space = {.type = XR_TYPE_ACTION_SPACE_CREATE_INFO,
                .action = input->poses[pose], .subactionPath = input->hands[hand],
                .poseInActionSpace.orientation.w = 1.0f};
            if (!input_ok(xrCreateActionSpace(session, &space, &input->spaces[hand][pose])))
                return false;
        }
    XrSessionActionSetsAttachInfo attach = {.type = XR_TYPE_SESSION_ACTION_SETS_ATTACH_INFO,
        .countActionSets = 1, .actionSets = &input->set};
    return input_ok(xrAttachSessionActionSets(session, &attach));
}

void quest_input_destroy(QuestInput *input)
{
    for (int hand = 0; hand < QUEST_HANDS; hand++)
        for (int pose = 0; pose < 2; pose++)
            if (input->spaces[hand][pose])
                xrDestroySpace(input->spaces[hand][pose]);
}

static bool locate_pose(XrSpace space, XrSpace local, XrTime time, XrPosef *pose)
{
    XrSpaceLocation location = {.type = XR_TYPE_SPACE_LOCATION};
    const XrSpaceLocationFlags valid = XR_SPACE_LOCATION_POSITION_VALID_BIT | XR_SPACE_LOCATION_ORIENTATION_VALID_BIT;
    if (XR_FAILED(xrLocateSpace(space, local, time, &location)) || (location.locationFlags & valid) != valid)
        return false;
    *pose = location.pose;
    return true;
}

void quest_input_locate(const QuestInput *input, XrSession session, XrSpace local,
    XrTime time, QuestHand hands[QUEST_HANDS])
{
    memset(hands, 0, QUEST_HANDS * sizeof *hands);
    XrActiveActionSet active = {.actionSet = input->set};
    XrActionsSyncInfo sync = {.type = XR_TYPE_ACTIONS_SYNC_INFO,
        .countActiveActionSets = 1, .activeActionSets = &active};
    if (xrSyncActions(session, &sync) != XR_SUCCESS)
        return;
    for (int i = 0; i < QUEST_HANDS; i++) {
        hands[i].aim_valid = locate_pose(input->spaces[i][QUEST_AIM], local, time, &hands[i].aim);
        hands[i].grip_valid = locate_pose(input->spaces[i][QUEST_GRIP], local, time, &hands[i].grip);
        XrActionStateGetInfo info = {.type = XR_TYPE_ACTION_STATE_GET_INFO,
            .action = input->trigger, .subactionPath = input->hands[i]};
        XrActionStateFloat trigger = {.type = XR_TYPE_ACTION_STATE_FLOAT};
        if (XR_SUCCEEDED(xrGetActionStateFloat(session, &info, &trigger)) && trigger.isActive)
            hands[i].trigger = trigger.currentState;
    }
}
