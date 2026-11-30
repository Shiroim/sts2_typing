using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using Typing.Scripts;

namespace Typing;

[ModInitializer(nameof(Initialize))]
public static class ChatMod
{
    static bool _initialized;

    public static void Initialize()
    {
        if (_initialized || NGame.Instance is not { } game)
            return;
        _initialized = true;

        var harmony = new Harmony("shiroi.typing");
        ChatLobbyNetwork.InstallPatch(harmony);
        ChatLineEdit.InstallInputPatch(harmony);
        game.CallDeferred(Node.MethodName.AddChild, new ChatPanel());
        ModConfigBridge.DeferredRegister();
    }
}
