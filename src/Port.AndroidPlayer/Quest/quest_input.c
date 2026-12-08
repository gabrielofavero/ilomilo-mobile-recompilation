#include "quest_input.h"
#include <android/log.h>
#include <stdio.h>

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
    const struct { XrAction action; const char *path; } paths[] = {
        {input->poses[QUEST_AIM], "/user/hand/left/input/aim/pose"},
        {input->poses[QUEST_AIM], "/user/hand/right/input/aim/pose"},
        {input->poses[QUEST_GRIP], "/user/hand/left/input/grip/pose"},
        {input->poses[QUEST_GRIP], "/user/hand/right/input/grip/pose"},
        {input->trigger, "/user/hand/left/input/trigger/value"},
        {input->trigger, "/user/hand/right/input/trigger/value"},
        {input->thumbstick, "/user/hand/left/input/thumbstick"},
        {input->thumbstick, "/user/hand/right/input/thumbstick"},
        {input->pause, "/user/hand/left/input/menu/click"},
        {input->toggle_mode, "/user/hand/left/input/x/click"},
        {input->cycle_zoom, "/user/hand/left/input/y/click"},
        {input->pick_up, "/user/hand/right/input/a/click"},
        {input->switch_character, "/user/hand/right/input/b/click"},
    };
    XrActionSuggestedBinding bindings[sizeof paths / sizeof paths[0]];
    const uint32_t count = sizeof bindings / sizeof bindings[0];
    for (uint32_t i = 0; i < count; i++) {
        bindings[i].action = paths[i].action;
        if (!input_ok(xrStringToPath(instance, paths[i].path, &bindings[i].binding)))
            return false;
    }
    XrInteractionProfileSuggestedBinding info = {.type = XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING,
        .countSuggestedBindings = count, .suggestedBindings = bindings};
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
        !create_action(input, XR_ACTION_TYPE_VECTOR2F_INPUT, "thumbstick", "Thumbstick", &input->thumbstick) ||
        !create_action(input, XR_ACTION_TYPE_BOOLEAN_INPUT, "pause", "Pause", &input->pause) ||
        !create_action(input, XR_ACTION_TYPE_BOOLEAN_INPUT, "pick_up", "Pick up box", &input->pick_up) ||
        !create_action(input, XR_ACTION_TYPE_BOOLEAN_INPUT, "switch_character", "Switch character",
            &input->switch_character) ||
        !create_action(input, XR_ACTION_TYPE_BOOLEAN_INPUT, "toggle_mode", "Full VR or mixed reality",
            &input->toggle_mode) ||
        !create_action(input, XR_ACTION_TYPE_BOOLEAN_INPUT, "cycle_zoom", "Cycle camera zoom",
            &input->cycle_zoom) ||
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

static bool button_down(XrSession session, XrAction action, XrPath hand)
{
    XrActionStateGetInfo info = {.type = XR_TYPE_ACTION_STATE_GET_INFO, .action = action, .subactionPath = hand};
    XrActionStateBoolean state = {.type = XR_TYPE_ACTION_STATE_BOOLEAN};
    return XR_SUCCEEDED(xrGetActionStateBoolean(session, &info, &state)) && state.isActive && state.currentState;
}

static XrVector2f read_thumbstick(XrSession session, XrAction action, XrPath hand)
{
    XrActionStateGetInfo info = {.type = XR_TYPE_ACTION_STATE_GET_INFO, .action = action, .subactionPath = hand};
    XrActionStateVector2f state = {.type = XR_TYPE_ACTION_STATE_VECTOR2F};
    if (XR_SUCCEEDED(xrGetActionStateVector2f(session, &info, &state)) && state.isActive)
        return state.currentState;
    return (XrVector2f){0};
}

void quest_input_locate(const QuestInput *input, XrSession session, XrSpace local,
    XrTime time, QuestHand hands[QUEST_HANDS], QuestControls *controls)
{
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
    controls->move = read_thumbstick(session, input->thumbstick, input->hands[0]);
    controls->camera = read_thumbstick(session, input->thumbstick, input->hands[1]);
    controls->pause = button_down(session, input->pause, input->hands[0]);
    controls->pick_up = button_down(session, input->pick_up, input->hands[1]);
    controls->switch_character = button_down(session, input->switch_character, input->hands[1]);
    controls->toggle_mode = button_down(session, input->toggle_mode, input->hands[0]);
    controls->cycle_zoom = button_down(session, input->cycle_zoom, input->hands[0]);
}
