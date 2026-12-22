using System.Runtime.InteropServices;
using LmdTogether.Core;
using LmdTogether.Steam;
using Steamworks;
using Steamworks.Data;
using UnityEngine;

namespace LmdTogether.Network;

internal delegate void PacketHandler(SteamId sender, PacketType type, PacketReader packet);

internal delegate void SnapshotHandler(SteamId rider, PacketReader packet);

internal sealed class RiderConnection
{
    public const SendType FastSend = SendType.Unreliable | SendType.NoNagle;
    public const float SendRateHz = 30f;

    private const int MaxPacketBytes = 64 * 1024;
    private const int MaxReceivedBytes = MaxPacketBytes - sizeof(ulong);
    private const double SnapshotsPerSecond = 90.0;
    private const double SnapshotBytesPerSecond = 128 * 1024;
    private const double SnapshotBurstSeconds = 1.0;
    private const double MessagesPerSecond = 20.0;
    private const double MessageBytesPerSecond = 32 * 1024;
    private const double MessageBurstSeconds = 2.0;
    private const float DropReportSeconds = 5f;
    private const float LinkCheckSeconds = 1f;
    private const int SentPayloadOffset = 1;
    private const int RelayedPayloadOffset = SentPayloadOffset + sizeof(ulong);
    private const float TrackKeptSeconds = 2f;

    private readonly SteamId _localId;
    private readonly byte[] _sendBuffer = new byte[MaxPacketBytes];
    private readonly byte[] _receiveBuffer = new byte[MaxPacketBytes];
    private readonly RateLimiter _snapshotLimiter =
        new(SnapshotsPerSecond, SnapshotBytesPerSecond, SnapshotBurstSeconds);
    private readonly RateLimiter _messageLimiter = new(MessagesPerSecond, MessageBytesPerSecond, MessageBurstSeconds);
    private readonly List<SteamId> _healthyLinks = new();
    private readonly Dictionary<SteamId, int> _dropped = new();
    private readonly Interval _dropReport = new(DropReportSeconds);
    private readonly Interval _linkCheck = new(LinkCheckSeconds);
    private readonly Dictionary<uint, PeerLink> _thinning = new();
    private readonly Dictionary<SteamId, (uint Hash, float SentAt)> _peerTracks = new();
    private readonly Dictionary<SteamId, HashSet<SteamId>> _meshLinks = new();
    private readonly Func<SteamId, bool> _isInMenu;

    private HostSocket? _host;
    private ClientConnection? _client;
    private PeerMesh? _mesh;
    private bool _areLinksSent;

    private RiderConnection(SteamId localId, SteamId hostId, Func<SteamId, bool> isInMenu)
    {
        _localId = localId;
        HostId = hostId;
        _isInMenu = isInMenu;
    }

    public event SnapshotHandler? SnapshotReceived;
    public event PacketHandler? PacketReceived;
    public event Action<SteamId>? PeerLeft;
    public event Action? Disconnected;

    public SteamId HostId { get; }
    public bool IsHost => _host is not null;
    public bool IsOpen => _host is not null || _client is { IsOpen: true };
    public bool HasPeers => _host is { Peers.Count: > 0 } || _client is { IsOpen: true };

    public static RiderConnection? Host(
        SteamId localId,
        Func<SteamId, bool> isLobbyMember,
        Func<SteamId, bool> isInMenu)
    {
        var connection = new RiderConnection(localId, localId, isInMenu);
        HostSocket? socket = SteamNetworkingSockets.CreateRelaySocket<HostSocket>();
        if (socket is null) return null;

        socket.Owner = connection;
        socket.IsLobbyMember = isLobbyMember;
        connection._host = socket;

        return connection;
    }

    public static RiderConnection? Connect(
        SteamId localId,
        SteamId hostId,
        Func<SteamId, bool> isMeshPeerAllowed,
        Func<SteamId, bool> isInMenu)
    {
        var connection = new RiderConnection(localId, hostId, isInMenu);
        ClientConnection? client = SteamNetworkingSockets.ConnectRelay<ClientConnection>(hostId);
        if (client is null) return null;

        client.Owner = connection;
        connection._client = client;
        connection._mesh = new PeerMesh(
            localId, hostId, isMeshPeerAllowed, connection.OnPeerMessage, connection.WantsSnapshot);

        return connection;
    }

    public static bool IsRelayNeeded(SteamId source, SteamId target, Dictionary<SteamId, HashSet<SteamId>> links)
    {
        bool isSourceLinked = links.TryGetValue(source, out HashSet<SteamId>? sourceLinks) &&
                              sourceLinks.Contains(target);
        bool isTargetLinked = links.TryGetValue(target, out HashSet<SteamId>? targetLinks) &&
                              targetLinks.Contains(source);
        return !isSourceLinked || !isTargetLinked;
    }

    public bool IsConnectedTo(SteamId rider) =>
        rider == _localId ||
        (_host?.Peers.ContainsValue(rider) ?? false) ||
        (_client is { IsOpen: true } && rider == HostId);

    public PacketWriter BeginPacket(PacketType type) => new(_sendBuffer, type);

    public void Send(in PacketWriter packet, SteamId except = default) =>
        SendToAll(packet.Length, SendType.Reliable, FindConnectionId(except));

    public PacketWriter BeginRiderMessage(PacketType type)
    {
        PacketWriter packet = BeginPacket(type);
        if (IsHost) packet.WriteSteamId(_localId);
        return packet;
    }

    public void SendRiderMessage(in PacketWriter packet, PacketType type) =>
        SendToAll(packet.Length, ChooseSendType(type));

    public PacketWriter BeginSnapshot() =>
        BeginRiderMessage(IsHost ? PacketType.RelayedSnapshot : PacketType.Snapshot);

    public void SendSnapshot(in PacketWriter packet)
    {
        if (_host is not null)
        {
            SendSnapshotToClients(_host, packet.Length, null, _localId);
            return;
        }

        if (_client is not { IsOpen: true } client) return;

        client.Connection.SendMessage(_sendBuffer, 0, packet.Length, FastSend);
        ReadOnlySpan<byte> payload = _sendBuffer.AsSpan(SentPayloadOffset, packet.Length - SentPayloadOffset);
        _mesh?.Send(_sendBuffer, packet.Length, RiderSnapshot.PeekHeader(payload));
    }

    public void Update(IReadOnlyList<SteamId> members)
    {
        _host?.Receive();
        _client?.Receive();
        if (_mesh?.Update(members) == true) _areLinksSent = false;

        if (!_areLinksSent && _mesh is not null && _client is { IsOpen: true })
        {
            _mesh.ListHealthyLinks(_healthyLinks);
            this.Send(new MeshLinksMessage(_healthyLinks.ToArray()));
            _areLinksSent = true;
        }

        if (_host is not null && _linkCheck.HasElapsed()) CheckLinks(_host);
    }

    public void Drop(SteamId rider)
    {
        if (_host is null) return;

        foreach ((uint id, SteamId peer) in _host.Peers.ToArray())
        {
            if (peer != rider) continue;

            _host.Peers.Remove(id);
            new Connection { Id = id }.Close();
            Log.Info($"Closed connection to {SteamUsers.ReadName(rider)}");
            ForgetPeer(rider, id);
        }
    }

    public void Stop()
    {
        if (_host is not null)
        {
            _host.Owner = null;
            _host.Close();
        }

        if (_client is not null)
        {
            _client.Owner = null;
            _client.Close();
        }

        _mesh?.Close();
        _host = null;
        _client = null;
        _mesh = null;
    }

    private static SendType ChooseSendType(PacketType type) =>
        type == PacketType.MenuPose ? FastSend : SendType.Reliable;

    private static bool IsRiderMessage(PacketType type) =>
        type is PacketType.Look or PacketType.RaceFinished or PacketType.Kick or PacketType.MenuPose
            or PacketType.Banana or PacketType.BananaTaken;

    private static void ReportInvalidPacket(Exception error)
    {
        if (error is not InvalidDataException) Log.Warning($"Packet failed ({error.GetBaseException().Message})");
    }

    private uint? FindConnectionId(SteamId rider)
    {
        if (_host is null || rider.Value == 0) return null;

        foreach ((uint connectionId, SteamId peer) in _host.Peers)
        {
            if (peer == rider) return connectionId;
        }

        return null;
    }

    private bool TryFindPeer(HostSocket host, Connection connection, uint? skipped, out SteamId peer)
    {
        peer = default;
        return connection.Id != skipped && host.Peers.TryGetValue(connection.Id, out peer);
    }

    private void SendToAll(int length, SendType sendType, uint? skipped = null)
    {
        if (_host is null)
        {
            if (_client is { IsOpen: true } client) client.Connection.SendMessage(_sendBuffer, 0, length, sendType);

            return;
        }

        foreach (Connection connection in _host.Connected)
        {
            if (TryFindPeer(_host, connection, skipped, out _))
            {
                connection.SendMessage(_sendBuffer, 0, length, sendType);
            }
        }
    }

    private void SendSnapshotToClients(HostSocket host, int length, uint? skipped, SteamId source)
    {
        ReadOnlySpan<byte> payload = _sendBuffer.AsSpan(RelayedPayloadOffset, length - RelayedPayloadOffset);
        SnapshotHeader header = RiderSnapshot.PeekHeader(payload);
        bool isOwn = source == _localId;

        foreach (Connection connection in host.Connected)
        {
            if (!TryFindPeer(host, connection, skipped, out SteamId peer)) continue;

            if (!isOwn && !IsRelayNeeded(source, peer, _meshLinks)) continue;

            if (!WantsSnapshot(peer, header.TrackHash, header.IsKeyframe)) continue;

            bool isSkipped = !header.IsKeyframe && _thinning.TryGetValue(connection.Id, out PeerLink? link) &&
                             link.ShouldSkipNext(source);
            if (isSkipped) continue;

            connection.SendMessage(_sendBuffer, 0, length, FastSend);
        }
    }

    private bool WantsSnapshot(SteamId peer, uint track, bool isKeyframe)
    {
        if (_isInMenu(peer)) return false;

        bool isTrackKnown = _peerTracks.TryGetValue(peer, out (uint Hash, float SentAt) known) &&
                            Time.unscaledTime - known.SentAt < TrackKeptSeconds;
        return !isTrackKnown || known.Hash == track || isKeyframe;
    }

    private void CheckLinks(HostSocket host)
    {
        foreach (Connection connection in host.Connected)
        {
            if (!host.Peers.TryGetValue(connection.Id, out SteamId peer)) continue;

            if (!_thinning.TryGetValue(connection.Id, out PeerLink? link))
            {
                _thinning[connection.Id] = link = new PeerLink();
            }

            if (link.Check(PeerLink.IsBackedUp(connection))) link.Report(peer);
        }
    }

    private void OnHostMessage(uint connectionId, SteamId sender, IntPtr data, int size)
    {
        if (size > MaxReceivedBytes || !TryCopy(data, size)) return;

        var type = (PacketType) _receiveBuffer[0];

        try
        {
            if (type == PacketType.Snapshot)
            {
                if (ReceiveSnapshot(sender, size)) RelaySnapshot(connectionId, sender, size);

                return;
            }

            if (!TryTakeMessage(sender, type, size)) return;

            var packet = new PacketReader(_receiveBuffer.AsSpan(1, size - 1));

            if (type == PacketType.MeshLinks)
            {
                ReceiveMeshLinks(sender, ref packet);
                return;
            }

            RaisePacketReceived(sender, type, packet);
            if (IsRiderMessage(type)) RelayMessage(connectionId, sender, type, size);
        }
        catch (Exception error)
        {
            ReportInvalidPacket(error);
        }
    }

    private bool TryTakeMessage(SteamId sender, PacketType type, int size)
    {
        RateLimiter limiter = type == PacketType.MenuPose ? _snapshotLimiter : _messageLimiter;
        if (limiter.TryTake(sender, size, Time.unscaledTimeAsDouble)) return true;

        CountDropped(sender);
        return false;
    }

    private void ReceiveMeshLinks(SteamId sender, ref PacketReader packet)
    {
        _meshLinks[sender] = MeshLinksMessage.Read(ref packet).Links.ToHashSet();
    }

    private bool ReceiveSnapshot(SteamId sender, int size)
    {
        if (!_snapshotLimiter.TryTake(sender, size, Time.unscaledTimeAsDouble))
        {
            CountDropped(sender);
            return false;
        }

        ReadOnlySpan<byte> payload = _receiveBuffer.AsSpan(SentPayloadOffset, size - SentPayloadOffset);
        SnapshotReceived?.Invoke(sender, new PacketReader(payload));
        _peerTracks[sender] = (RiderSnapshot.PeekHeader(payload).TrackHash, Time.unscaledTime);
        return true;
    }

    private int BeginRelay(PacketType type, SteamId sender, int size)
    {
        PacketWriter relay = BeginPacket(type);
        relay.WriteSteamId(sender);
        relay.WriteBytes(_receiveBuffer.AsSpan(SentPayloadOffset, size - SentPayloadOffset));
        return relay.Length;
    }

    private void RelaySnapshot(uint connectionId, SteamId sender, int size)
    {
        if (_host is null) return;

        int length = BeginRelay(PacketType.RelayedSnapshot, sender, size);
        SendSnapshotToClients(_host, length, connectionId, sender);
    }

    private void RelayMessage(uint connectionId, SteamId sender, PacketType type, int size) =>
        SendToAll(BeginRelay(type, sender, size), ChooseSendType(type), connectionId);

    private void RaisePacketReceived(SteamId sender, PacketType type, PacketReader packet)
    {
        try
        {
            PacketReceived?.Invoke(sender, type, packet);
        }
        catch (Exception error) when (error is not InvalidDataException)
        {
            Log.Warning($"Packet failed ({error.GetBaseException().Message})");
        }
    }

    private void OnPeerMessage(SteamId sender, IntPtr data, int size)
    {
        if (!TryCopy(data, size) || (PacketType) _receiveBuffer[0] != PacketType.Snapshot) return;

        try
        {
            ReceiveSnapshot(sender, size);
        }
        catch (Exception error)
        {
            ReportInvalidPacket(error);
        }
    }

    private void ForgetPeer(SteamId peer, uint connectionId)
    {
        _thinning.Remove(connectionId);
        if (_host is not null && _host.Peers.ContainsValue(peer)) return;

        _snapshotLimiter.Forget(peer);
        _messageLimiter.Forget(peer);
        _peerTracks.Remove(peer);
        _meshLinks.Remove(peer);
        PeerLeft?.Invoke(peer);
    }

    private void CountDropped(SteamId sender)
    {
        _dropped[sender] = _dropped.GetValueOrDefault(sender) + 1;
        if (!_dropReport.HasElapsed()) return;

        foreach ((SteamId rider, int count) in _dropped)
        {
            Log.Warning($"Dropped {count} packets from {SteamUsers.ReadName(rider)}");
        }

        _dropped.Clear();
    }

    private void OnClientMessage(IntPtr data, int size)
    {
        if (!TryCopy(data, size)) return;

        try
        {
            var packet = new PacketReader(_receiveBuffer.AsSpan(0, size));
            var type = (PacketType) packet.ReadByte();

            if (type != PacketType.RelayedSnapshot)
            {
                SteamId sender = IsRiderMessage(type) ? packet.ReadSteamId() : HostId;
                PacketReceived?.Invoke(sender, type, packet);
                return;
            }

            SteamId rider = packet.ReadSteamId();
            SnapshotReceived?.Invoke(rider, packet);
        }
        catch (Exception error)
        {
            ReportInvalidPacket(error);
        }
    }

    private bool TryCopy(IntPtr data, int size)
    {
        if (size <= 0 || size > MaxPacketBytes) return false;

        Marshal.Copy(data, _receiveBuffer, 0, size);
        return true;
    }

    private sealed class HostSocket : SocketManager
    {
        public RiderConnection? Owner { get; set; }
        public Func<SteamId, bool>? IsLobbyMember { get; set; }
        public Dictionary<uint, SteamId> Peers { get; } = new();

        public override void OnConnecting(Connection connection, ConnectionInfo info)
        {
            SteamId rider = info.Identity.SteamId;

            if (IsLobbyMember?.Invoke(rider) == true)
            {
                base.OnConnecting(connection, info);
                return;
            }

            Log.Info($"Refused connection from {SteamUsers.ReadName(rider)}, not in lobby");
            connection.Close();
        }

        public override void OnConnected(Connection connection, ConnectionInfo info)
        {
            base.OnConnected(connection, info);
            Peers[connection.Id] = info.Identity.SteamId;
            Log.Info($"{SteamUsers.ReadName(info.Identity.SteamId)} connected");
        }

        public override void OnDisconnected(Connection connection, ConnectionInfo info)
        {
            base.OnDisconnected(connection, info);
            if (!Peers.Remove(connection.Id, out SteamId peer)) return;

            Log.Info($"{SteamUsers.ReadName(peer)} disconnected ({info.EndReason})");
            Owner?.ForgetPeer(peer, connection.Id);
        }

        public override void OnMessage(
            Connection connection,
            NetIdentity identity,
            IntPtr data,
            int size,
            long messageNum,
            long recvTime,
            int channel) =>
            Owner?.OnHostMessage(connection.Id, identity.SteamId, data, size);
    }

    private sealed class ClientConnection : ConnectionManager
    {
        public RiderConnection? Owner { get; set; }
        public bool IsOpen { get; private set; }

        public override void OnConnected(ConnectionInfo info)
        {
            base.OnConnected(info);
            IsOpen = true;
            Log.Info("Connected to host");
        }

        public override void OnDisconnected(ConnectionInfo info)
        {
            base.OnDisconnected(info);
            Log.Info(IsOpen ? $"Host disconnected ({info.EndReason})" : $"Host unreachable ({info.EndReason})");
            IsOpen = false;

            Owner?.Disconnected?.Invoke();
        }

        public override void OnMessage(IntPtr data, int size, long messageNum, long recvTime, int channel) =>
            Owner?.OnClientMessage(data, size);
    }
}
