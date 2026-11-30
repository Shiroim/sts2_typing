using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Reaction;

namespace Typing;

[HarmonyPatch(typeof(NReactionContainer), nameof(NReactionContainer.InitializeNetworking), typeof(INetGameService))]
internal static class ChatLobbyNetwork
{
    internal static INetGameService? Service { get; private set; }
    internal static event Action? ServiceChanged;

    static Action<NetErrorInfo>? _disconnectHandler;

    internal static void InstallPatch(Harmony harmony)
    {
        // New and loaded multiplayer lobbies initialize the shared reaction container.
        try
        {
            harmony.CreateClassProcessor(typeof(ChatLobbyNetwork)).Patch();
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Typing] Could not observe lobby network initialization: {ex.Message}");
        }
    }

    [HarmonyPostfix]
    static void OnLobbyInitialized(NReactionContainer __instance, INetGameService __0)
    {
        if (!ReferenceEquals(NGame.Instance?.ReactionContainer, __instance))
            return;

        try
        {
            SetService(__0.Type.IsMultiplayer() ? __0 : null);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Typing] Could not track the current lobby: {ex.Message}");
        }
    }

    static void SetService(INetGameService? service)
    {
        if (ReferenceEquals(Service, service))
            return;

        var previous = Service;
        var previousHandler = _disconnectHandler;
        Service = service;
        _disconnectHandler = null;
        if (previous is not null && previousHandler is not null)
        {
            try { previous.Disconnected -= previousHandler; }
            catch (Exception ex)
            {
                GD.PushWarning($"[Typing] Could not remove the previous lobby disconnect handler: {ex.Message}");
            }
        }

        if (service is not null)
        {
            Action<NetErrorInfo>? disconnectHandler = null;
            disconnectHandler = _ =>
            {
                if (ReferenceEquals(_disconnectHandler, disconnectHandler))
                    SetService(null);
            };
            _disconnectHandler = disconnectHandler;
            try { service.Disconnected += disconnectHandler; }
            catch (Exception ex)
            {
                GD.PushWarning($"[Typing] Could not observe this lobby's disconnection: {ex.Message}");
            }
        }

        try
        {
            ServiceChanged?.Invoke();
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Typing] Could not switch the chat connection: {ex.Message}");
        }
    }
}
