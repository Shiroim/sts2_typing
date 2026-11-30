using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Reaction;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using Typing;

public partial class NetworkRegression : Node
{
    const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    public override async void _Ready()
    {
        try
        {
            await CheckRooms();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await DrainDeferred();
            GD.Print("TYPING_NETWORK_PASS");
            GetTree().Quit();
        }
        catch (Exception ex)
        {
            GD.PrintErr(ex);
            GetTree().Quit(1);
        }
    }

    async Task CheckRooms()
    {
        RegisterTypingMessage();
        var game = new NGame();
        var reactions = new NReactionContainer();
        Property(typeof(NGame), "Instance").SetValue(null, game);
        Property(typeof(NGame), "ReactionContainer").SetValue(game, reactions);
        game.AddChild(reactions);
        ChatMod.Initialize();
        ChatMod.Initialize();
        await DrainDeferred();
        var panel = game.GetChildren().OfType<ChatPanel>().Single();
        game.RemoveChild(panel);
        AddChild(panel);
        var input = Field<LineEdit>(panel, "_chatInput");

        var version = new PeerVersionInfo { version = "v0.114.0", idDatabaseHash = 17, gameplayAffectingMods = ["typing"] };
        var host = new NetHostGameService(version);
        var transport = new LoopbackHost(host);
        Check(await host.StartTestHost(transport, 2) is null, "start test host");
        var sendingClient = ConnectClient(host, transport, version, 42);
        var receivingClient = ConnectClient(host, transport, version, 43);
        var senderInbox = new List<(string, ulong)>();
        var receiverInbox = new List<(string, ulong)>();
        sendingClient.RegisterMessageHandler<ChatMessage>((message, sender) => senderInbox.Add((message.text, sender)));
        receivingClient.RegisterMessageHandler<ChatMessage>((message, sender) => receiverInbox.Add((message.text, sender)));

        input.Text = "房主消息 🐱";
        reactions.InitializeNetworking(host);
        Check(input.Text == "房主消息 🐱", "first binding preserves the draft");
        Check(Invoke<bool>(panel, "SubmitMessage"), "host sends from the real chat panel");
        transport.Pump();
        Check(senderInbox.SequenceEqual(new[] { (input.Text, 1UL) }) && receiverInbox.SequenceEqual(senderInbox), "host sends to both clients");

        panel._Process(6);
        await ToSignal(GetTree().CreateTimer(0.8), SceneTreeTimer.SignalName.Timeout);
        var chatContainer = Field<Control>(panel, "_chatContainer");
        Check(!chatContainer.IsVisibleInTree(), "host chat fades before the next incoming message");
        const string clientText = "中文 / emoji ⚡";
        sendingClient.SendMessage(new ChatMessage { text = clientText });
        transport.Pump();
        await DrainDeferred();
        Check(History(panel).Any(line => line.Contains(clientText)), "incoming text appears without keyboard input");
        Check(chatContainer.IsVisibleInTree() && !input.HasFocus(), "receiving wakes the faded panel without taking keyboard focus");
        Check(senderInbox.Count == 1 && receiverInbox[^1] == (clientText, 42UL), "client message is relayed with the original sender and no duplicate echo");
        Check(transport.ChatTransfers == 4, "chat uses four reliable serialized transfers");

        var otherModContainer = new NReactionContainer();
        otherModContainer.InitializeNetworking(new FaultyService());
        Check(ReferenceEquals(Field<INetGameService>(panel, "_netService"), host), "another mod's reaction container cannot steal the session");
        otherModContainer.DeinitializeNetworking();
        otherModContainer.Free();

        var runManager = RunManager.Instance;
        Property(typeof(RunManager), "State").SetValue(runManager, RuntimeHelpers.GetUninitializedObject(typeof(RunState)));
        Property(typeof(RunManager), "NetService").SetValue(runManager, host);
        Invoke<object?>(panel, "ManageNetworkLifecycle");
        Check(History(panel).Length == 2, "lobby history survives entry into the same network run");
        Property(typeof(RunManager), "State").SetValue(runManager, null);

        sendingClient.SendMessage(new ChatMessage { text = "queued from the old room" });
        transport.Pump();
        host.Disconnect(NetError.Quit, now: true);
        Check(History(panel).Length == 0 && input.Text.Length == 0, "leaving clears history and draft immediately");

        await CheckTransportFailures(panel, input, reactions);
        panel.QueueFree();
        await DrainDeferred();
        Property(typeof(NGame), "Instance").SetValue(null, null);
        game.Free();
    }

    async Task CheckTransportFailures(ChatPanel panel, LineEdit input, NReactionContainer reactions)
    {
        var failing = new FaultyService { FailRegister = true, FailUnregister = true, FailDisconnectRemoval = true };
        reactions.InitializeNetworking(failing);
        var firstRegistration = failing.ChatHandlers.Single();
        var oldDisconnect = (Action<NetErrorInfo>)failing.DisconnectHandler!.GetInvocationList()[^1];
        failing.FailRegister = false;
        Invoke<object?>(panel, "ManageNetworkLifecycle");
        firstRegistration(new ChatMessage { text = "stale partial registration" }, 42);
        failing.ChatHandlers[^1](new ChatMessage { text = "new room" }, 43);
        await DrainDeferred();
        Check(History(panel) is [var current] && current.Contains("new room"), "queued old-room messages and partially registered handlers cannot leak into a new room");

        failing.FailSend = true;
        input.Text = "keep this draft";
        Check(!Invoke<bool>(panel, "SubmitMessage") && input.Text == "keep this draft" && History(panel).Length == 1,
            "failed sends keep the draft with no success echo");
        failing.FailSend = false;
        Check(Invoke<bool>(panel, "SubmitMessage") && History(panel).Length == 2, "the same room recovers on send retry");

        var replacement = new FaultyService();
        reactions.InitializeNetworking(replacement);
        oldDisconnect(new NetErrorInfo(NetError.Quit, true));
        Check(ReferenceEquals(Field<INetGameService>(panel, "_netService"), replacement), "a late old-room disconnect cannot clear the replacement");
        replacement.Disconnect(NetError.Quit);
        Check(Field<INetGameService?>(panel, "_netService") is null, "active room disconnect clears the binding");
    }

    async Task DrainDeferred()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    static NetClientGameService ConnectClient(NetHostGameService host, LoopbackHost transport, PeerVersionInfo version, ulong id)
    {
        var client = new NetClientGameService(version);
        client.Initialize(new LoopbackClient(client, transport, id), PlatformType.None);
        transport.Clients.Add(id, client);
        client.OnConnectedToHost();
        host.OnPeerConnected(id);
        transport.Pump();
        Check(client.IsConnected && host.ConnectedPeers.Any(peer => peer.peerId == id), $"game handshake for peer {id}");
        host.SetPeerReadyForBroadcasting(id);
        return client;
    }

    static void RegisterTypingMessage()
    {
        var typing = new Mod
        {
            path = "res://",
            state = ModLoadState.Loaded,
            manifest = new ModManifest { id = "typing", affectsGameplay = true },
            assemblies = [typeof(ChatMessage).Assembly]
        };
        ((IList<Mod>)ModManager.Mods).Add(typing);
        Property(typeof(ModManager), "State").SetValue(null, ModManagerState.Initialized);
        MegaCrit.Sts2.Core.Modding.AssemblyInfo.Init();
        MessageTypes.Initialize();
    }

    static void Check(bool passed, string scenario)
    {
        if (!passed)
            throw new InvalidOperationException(scenario);
        GD.Print($"PASS {scenario}");
    }

    static string[] History(ChatPanel panel) => Field<VBoxContainer>(panel, "_messageList").GetChildren().OfType<RichTextLabel>()
        .Select(label => label.GetParsedText()).ToArray();
    static PropertyInfo Property(Type type, string name) => type.GetProperty(name, BindingFlags.Static | BindingFlags.Public | PrivateInstance)!;
    static T Field<T>(ChatPanel target, string name) => (T)typeof(ChatPanel).GetField(name, PrivateInstance)!.GetValue(target)!;
    static T Invoke<T>(ChatPanel target, string name) => (T)typeof(ChatPanel).GetMethod(name, PrivateInstance)!.Invoke(target, null)!;
}
