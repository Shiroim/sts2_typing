using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace Typing;

[HarmonyPatch(typeof(NControllerManager), nameof(NControllerManager._Input), typeof(InputEvent))]
internal partial class ChatLineEdit : LineEdit
{
    internal static void InstallInputPatch(Harmony harmony)
    {
        try
        {
            harmony.CreateClassProcessor(typeof(ChatLineEdit)).Patch();
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[typing] Could not adapt keyboard navigation while editing chat: {ex}");
        }
    }

    // The game detects directional keys before Godot delivers them to the focused editor.
    [HarmonyPrefix]
    static bool AllowInputModeDetection(NControllerManager __instance, InputEvent __0) =>
        __0 is not InputEventKey || __instance.GetViewport().GuiGetFocusOwner() is not ChatLineEdit;
}
