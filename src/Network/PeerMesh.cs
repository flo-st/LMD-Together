using LmdTogether.Core;
using LmdTogether.Steam;
using Steamworks;
using Steamworks.Data;
using UnityEngine;

namespace LmdTogether.Network;

internal readonly record struct MeshLinksMessage(SteamId[] Links) : IPacketMessage
{
    private const int MaxLinks = 16;

    public PacketType Type => PacketType.MeshLinks;

    public void Write(ref PacketWriter packet)
    {
        int count = Math.Min(Links.Length, MaxLinks);
        packet.WriteByte((byte) count);

        for (var index = 0; index < count; index++)
        {
            packet.WriteSteamId(Links[index]);
        }
    }

    public static MeshLinksMessage Read(ref PacketReader packet)
    {
        var links = new SteamId[packet.ReadByteCount(MaxLinks)];

        for (var index = 0; index < links.Length; index++)
        {
            links[index] = packet.ReadSteamId();
        }

        return new MeshLinksMessage(links);
    }
}

internal sealed class PeerMesh
{
    private const float MeshCheckSeconds = 1f;
    private const float ConnectRetrySeconds = 5f;

    private readonly SteamId _localId;
    private readonly SteamId _hostId;
    private readonly Func<SteamId, bool> _isAdmitted;
    private readonly Action<SteamId, IntPtr, int> _onMessage;
    private readonly Func<SteamId, uint, bool, bool> _wantsSnapshot;
    private readonly MeshSocket? _socket;
    private readonly Dictionary<SteamId, PeerConnection> _outgoing = new();
    private readonly Dictionary<SteamId, float> _retryAt = new();
    private readonly Dictionary<SteamId, PeerLink> _thinning = new();
    private readonly List<SteamId> _gone = new();
    private readonly List<uint> _refused = new();
    private readonly Interval _meshCheck = new(MeshCheckSeconds);

    private Dictionary<SteamId, Connection> _links = new();
    private Dictionary<SteamId, Connection> _open = new();

    public PeerMesh(
        SteamId localId,
        SteamId hostId,
        Func<SteamId, bool> isAdmitted,
        Action<SteamId, IntPtr, int> onMessage,
        Func<SteamId, uint, bool, bool> wantsSnapshot)
    {
        _localId = localId;
        _hostId = hostId;
        _isAdmitted = isAdmitted;
        _onMessage = onMessage;
        _wantsSnapshot = wantsSnapshot;
        _socket = SteamNetworkingSockets.CreateRelaySocket<MeshSocket>();

        if (_socket is null)
        {
            Log.Warning("Peer socket unavailable, snapshots go through host");
            return;
        }

        _socket.Owner = this;
    }

    public static bool IsConnector(SteamId localId, SteamId peer) => localId.Value < peer.Value;

    public bool Update(IReadOnlyList<SteamId> members)
    {
        _socket?.Receive();

        foreach (PeerConnection outgoing in _outgoing.Values)
        {
            outgoing.Receive();
        }

        if (!_meshCheck.HasElapsed()) return false;

        ConnectMissing(members);
        CloseRefused();
        bool hasThinningChanged = CheckThinning();
        return RefreshLinks() || hasThinningChanged;
    }

    public void ListHealthyLinks(List<SteamId> healthy)
    {
        healthy.Clear();

        foreach (SteamId peer in _links.Keys)
        {
            if (!_thinning.TryGetValue(peer, out PeerLink? link) || !link.IsThinned) healthy.Add(peer);
        }
    }

    public void Send(byte[] buffer, int length, SnapshotHeader header)
    {
        foreach ((SteamId peer, Connection connection) in _links)
        {
            if (!_wantsSnapshot(peer, header.TrackHash, header.IsKeyframe)) continue;

            bool isSkipped = !header.IsKeyframe && _thinning.TryGetValue(peer, out PeerLink? link) &&
                             link.ShouldSkipNext(_localId);
            if (!isSkipped) connection.SendMessage(buffer, 0, length, RiderConnection.FastSend);
        }
    }

    public void Close()
    {
        foreach (PeerConnection outgoing in _outgoing.Values)
        {
            Drop(outgoing);
        }

        _outgoing.Clear();
        _links.Clear();
        if (_socket is null) return;

        _socket.Owner = null;
        _socket.Close();
    }

    private static void Drop(PeerConnection outgoing)
    {
        outgoing.Owner = null;
        outgoing.Close();
    }

    private void ConnectMissing(IReadOnlyList<SteamId> members)
    {
        _gone.Clear();

        foreach ((SteamId peer, PeerConnection outgoing) in _outgoing)
        {
            if (outgoing.HasEnded || !_isAdmitted(peer)) _gone.Add(peer);
        }

        foreach (SteamId peer in _gone)
        {
            Drop(_outgoing[peer]);
            _outgoing.Remove(peer);
        }

        for (var index = 0; index < members.Count; index++)
        {
            SteamId peer = members[index];
            bool isWanted = peer != _localId && peer != _hostId && IsConnector(_localId, peer);
            if (!isWanted || _outgoing.ContainsKey(peer)) continue;

            if (_retryAt.TryGetValue(peer, out float retryAt) && Time.unscaledTime < retryAt) continue;

            _retryAt[peer] = Time.unscaledTime + ConnectRetrySeconds;
            PeerConnection? outgoing = SteamNetworkingSockets.ConnectRelay<PeerConnection>(peer);
            if (outgoing is null) continue;

            outgoing.Owner = this;
            outgoing.Peer = peer;
            _outgoing[peer] = outgoing;
        }
    }

    private bool RefreshLinks()
    {
        _open.Clear();

        foreach ((SteamId peer, PeerConnection outgoing) in _outgoing)
        {
            if (outgoing.IsOpen) _open[peer] = outgoing.Connection;
        }

        if (_socket is not null)
        {
            foreach ((SteamId peer, Connection connection) in _socket.Peers.Values)
            {
                _open.TryAdd(peer, connection);
            }
        }

        bool hasChanged = _open.Count != _links.Count;

        foreach ((SteamId peer, Connection connection) in _open)
        {
            hasChanged |= !_links.TryGetValue(peer, out Connection known) || known.Id != connection.Id;
        }

        if (!hasChanged) return false;

        (_links, _open) = (_open, _links);
        Log.Info($"Direct peer links {_links.Count}");

        _gone.Clear();

        foreach (SteamId peer in _thinning.Keys)
        {
            if (!_links.ContainsKey(peer)) _gone.Add(peer);
        }

        foreach (SteamId peer in _gone)
        {
            _thinning.Remove(peer);
        }

        return true;
    }

    private bool CheckThinning()
    {
        var hasChanged = false;

        foreach ((SteamId peer, Connection connection) in _links)
        {
            if (!_thinning.TryGetValue(peer, out PeerLink? link)) _thinning[peer] = link = new PeerLink();

            if (!link.Check(PeerLink.IsBackedUp(connection))) continue;

            link.Report(peer);
            hasChanged = true;
        }

        return hasChanged;
    }

    private void CloseRefused()
    {
        if (_socket is null) return;

        _refused.Clear();

        foreach ((uint id, (SteamId peer, Connection connection)) in _socket.Peers)
        {
            if (_isAdmitted(peer)) continue;

            connection.Close();
            _refused.Add(id);
        }

        foreach (uint id in _refused)
        {
            _socket.Peers.Remove(id);
        }
    }

    private bool IsAccepted(SteamId peer) => _isAdmitted(peer) && IsConnector(peer, _localId);

    private sealed class MeshSocket : SocketManager
    {
        public PeerMesh? Owner { get; set; }
        public Dictionary<uint, (SteamId Peer, Connection Connection)> Peers { get; } = new();

        public override void OnConnecting(Connection connection, ConnectionInfo info)
        {
            if (Owner?.IsAccepted(info.Identity.SteamId) == true) base.OnConnecting(connection, info);
            else connection.Close();
        }

        public override void OnConnected(Connection connection, ConnectionInfo info)
        {
            base.OnConnected(connection, info);
            Peers[connection.Id] = (info.Identity.SteamId, connection);
        }

        public override void OnDisconnected(Connection connection, ConnectionInfo info)
        {
            base.OnDisconnected(connection, info);
            Peers.Remove(connection.Id);
        }

        public override void OnMessage(
            Connection connection,
            NetIdentity identity,
            IntPtr data,
            int size,
            long messageNum,
            long recvTime,
            int channel) =>
            Owner?._onMessage(identity.SteamId, data, size);
    }

    private sealed class PeerConnection : ConnectionManager
    {
        public PeerMesh? Owner { get; set; }
        public SteamId Peer { get; set; }
        public bool IsOpen { get; private set; }
        public bool HasEnded { get; private set; }

        public override void OnConnected(ConnectionInfo info)
        {
            base.OnConnected(info);
            IsOpen = true;
        }

        public override void OnDisconnected(ConnectionInfo info)
        {
            base.OnDisconnected(info);
            IsOpen = false;
            HasEnded = true;
        }

        public override void OnMessage(IntPtr data, int size, long messageNum, long recvTime, int channel) =>
            Owner?._onMessage(Peer, data, size);
    }
}
