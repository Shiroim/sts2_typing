using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Quality;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using MegaCrit.Sts2.Core.Nodes.Reaction;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.TestSupport;
using Typing;

// Services send and parse the real packet bytes. Only the transport is in-memory.
sealed class LoopbackHost(INetHostHandler host) : AbstractTestNetHost(host)
{
    readonly Queue<Action> _packets = new();
    bool _connected;
    public Dictionary<ulong, NetClientGameService> Clients { get; } = new();
    public int ChatTransfers { get; private set; }
    public override IEnumerable<ulong> ConnectedPeerIds => Clients.Keys;
    public override bool IsConnected => _connected;
    public override ulong NetId => 1;

    public override Task<NetErrorInfo?> StartHost(int maxClients)
    {
        _connected = true;
        return Task.FromResult<NetErrorInfo?>(null);
    }

    public override void Update() => Pump();
    public override void SetHostIsClosed(bool isClosed) { }
    public override void DisconnectClient(ulong id, NetError reason, bool now = false, string? debugReason = null)
        => throw new InvalidOperationException($"Unexpected client disconnect {id}: {reason}");
    public override void StopHost(NetError reason, bool now = false)
    {
        _connected = false;
        _handler.OnDisconnected(new NetErrorInfo(reason, true));
    }

    public override string? GetRawLobbyIdentifier() => null;

    public override void SendMessageToAll(byte[] bytes, int length, NetTransferMode mode, int channel = 0)
    {
        foreach (var id in Clients.Keys)
            SendMessageToClient(id, bytes, length, mode, channel);
    }

    public override void SendMessageToClient(ulong id, byte[] bytes, int length, NetTransferMode mode, int channel = 0)
    {
        var packet = CopyPacket(bytes, length, mode);
        _packets.Enqueue(() => Clients[id].OnPacketReceived(NetId, packet, mode, channel));
    }

    public void SendFromClient(ulong id, byte[] bytes, int length, NetTransferMode mode, int channel)
    {
        var packet = CopyPacket(bytes, length, mode);
        _packets.Enqueue(() => _handler.OnPacketReceived(id, packet, mode, channel));
    }

    byte[] CopyPacket(byte[] bytes, int length, NetTransferMode mode)
    {
        if (bytes[0] == MessageTypes.TypeToId<ChatMessage>())
        {
            if (mode != NetTransferMode.Reliable)
                throw new InvalidOperationException("Chat did not use reliable transport.");
            ChatTransfers++;
        }
        return bytes[..length];
    }

    public void Pump()
    {
        while (_packets.TryDequeue(out var deliver))
            deliver();
    }
}

sealed class LoopbackClient(INetClientHandler client, LoopbackHost transport, ulong id) : NetClient(client)
{
    public override bool IsConnected => true;
    public override ulong NetId => id;
    public override ulong HostNetId => transport.NetId;
    public override void Update() => transport.Pump();
    public override void SendMessageToHost(byte[] bytes, int length, NetTransferMode mode, int channel = 0)
        => transport.SendFromClient(NetId, bytes, length, mode, channel);
    public override void DisconnectFromHost(NetError reason, bool now = false) => throw new InvalidOperationException(reason.ToString());
    public override string? GetRawLobbyIdentifier() => null;
}

sealed class FaultyService : INetGameService
{
    public bool FailRegister { get; set; }
    public bool FailUnregister { get; set; }
    public bool FailSend { get; set; }
    public bool FailDisconnectRemoval { get; set; }
    public List<MessageHandlerDelegate<ChatMessage>> ChatHandlers { get; } = new();
    public Action<NetErrorInfo>? DisconnectHandler { get; private set; }
    public bool IsConnected { get; private set; } = true;
    public bool IsGameLoading => false;
    public ulong NetId => 46;
    public NetGameType Type => NetGameType.Host;
    public PlatformType Platform => PlatformType.None;
    public PeerVersionInfo LocalVersion => default;

    public event Action<NetErrorInfo>? Disconnected
    {
        add => DisconnectHandler += value;
        remove
        {
            // Isolate failure in Typing's optional observer. The base lobby still disconnects.
            if (FailDisconnectRemoval && value?.Method.DeclaringType != typeof(NReactionContainer))
                throw new InvalidOperationException("test disconnect removal failure");
            DisconnectHandler -= value;
        }
    }

    public void RegisterMessageHandler<T>(MessageHandlerDelegate<T> handler) where T : INetMessage
    {
        if (handler is MessageHandlerDelegate<ChatMessage> chatHandler)
        {
            ChatHandlers.Add(chatHandler);
            if (FailRegister)
                throw new InvalidOperationException("test partial registration failure");
        }
    }

    public void UnregisterMessageHandler<T>(MessageHandlerDelegate<T> handler) where T : INetMessage
    {
        if (handler is MessageHandlerDelegate<ChatMessage> chatHandler)
        {
            if (FailUnregister)
                throw new InvalidOperationException("test unregister failure");
            ChatHandlers.Remove(chatHandler);
        }
    }

    public void SendMessage<T>(T message, ulong playerId) where T : INetMessage => SendMessage(message);

    public void SendMessage<T>(T message) where T : INetMessage
    {
        if (FailSend)
            throw new InvalidOperationException("test send failure");
    }

    public void Disconnect(NetError reason, bool now = false)
    {
        IsConnected = false;
        DisconnectHandler?.Invoke(new NetErrorInfo(reason, true));
    }

    public void Update() { }
    public void SetGameLoading(bool isLoading) { }
    public void SetBufferMessages(bool bufferMessages) { }
    public ConnectionStats? GetStatsForPeer(ulong peerId) => null;
    public string? GetRawLobbyIdentifier() => null;
}
