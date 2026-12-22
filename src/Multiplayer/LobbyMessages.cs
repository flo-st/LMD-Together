using LmdTogether.Game;
using LmdTogether.Network;
using Steamworks;

namespace LmdTogether.Multiplayer;

internal enum LobbyPhase : byte
{
    Gathering,
    Riding,
}

internal enum ReadyState : byte
{
    NotReady,
    Following,
    Arrived,
    Ready,
}

internal enum RiderIssue : byte
{
    None,
    CantReachPage,
    OtherDailyRide,
}

internal readonly record struct ReadyMessage(
    int Round,
    ReadyState Ready,
    MenuStage Stage,
    RiderIssue Issue,
    string[]? Locked,
    bool IsSpectator) : IPacketMessage
{
    private const int MaxLocked = 1024;

    public PacketType Type => PacketType.Ready;

    public void Write(ref PacketWriter packet)
    {
        packet.WriteInt32(Round);
        packet.WriteByte((byte) Ready);
        packet.WriteByte((byte) Stage);
        packet.WriteByte((byte) Issue);
        packet.WriteBool(IsSpectator);
        packet.WriteBool(Locked is not null);
        if (Locked is null) return;

        int count = Math.Min(Locked.Length, MaxLocked);

        packet.WriteUInt16(count);

        for (var index = 0; index < count; index++)
        {
            packet.WriteString(Locked[index]);
        }
    }

    public static ReadyMessage Read(ref PacketReader packet)
    {
        int round = packet.ReadInt32();
        ReadyState ready = packet.ReadEnum(ReadyState.NotReady);
        MenuStage stage = packet.ReadEnum<MenuStage>();
        RiderIssue issue = packet.ReadEnum(RiderIssue.None);
        bool isSpectator = packet.ReadBool();
        if (!packet.ReadBool()) return new ReadyMessage(round, ready, stage, issue, null, isSpectator);

        var locked = new string[packet.ReadCount(MaxLocked)];

        for (var index = 0; index < locked.Length; index++)
        {
            locked[index] = packet.ReadString();
        }

        return new ReadyMessage(round, ready, stage, issue, locked, isSpectator);
    }
}

internal readonly record struct RosterEntry(
    SteamId Id,
    ReadyState Ready,
    bool IsConnected,
    RiderIssue Issue,
    bool IsRiding,
    int Wins,
    bool IsSpectator)
{
    public void Write(ref PacketWriter packet)
    {
        packet.WriteSteamId(Id);
        packet.WriteByte((byte) Ready);
        packet.WriteBool(IsConnected);
        packet.WriteByte((byte) Issue);
        packet.WriteBool(IsRiding);
        packet.WriteUInt16(Wins);
        packet.WriteBool(IsSpectator);
    }

    public static RosterEntry Read(ref PacketReader packet) => new(
        packet.ReadSteamId(),
        packet.ReadEnum(ReadyState.NotReady),
        packet.ReadBool(),
        packet.ReadEnum(RiderIssue.None),
        packet.ReadBool(),
        packet.ReadUInt16(),
        packet.ReadBool());
}

internal readonly record struct StartMessage(MenuStage Stage, string Code) : IPacketMessage
{
    public PacketType Type => PacketType.StartLevel;

    public void Write(ref PacketWriter packet)
    {
        packet.WriteByte((byte) Stage);
        packet.WriteString(Code);
    }

    public static StartMessage Read(ref PacketReader packet) =>
        new(packet.ReadEnum<MenuStage>(), packet.ReadString());
}

internal readonly record struct RidePick(
    MenuStage Stage,
    string Mountain,
    string MountainTime,
    bool IsNight,
    string Trail,
    string Mode)
{
    public string? FindLocked(string[] locked)
    {
        if (Has(locked, Mountain)) return "Mountain";

        if (Has(locked, MountainTime)) return IsNight ? "Night" : "Day";

        if (Stage != MenuStage.Mountain && Has(locked, Trail)) return "Trail";

        bool isModePicked = Stage is MenuStage.Mode or MenuStage.Bike or MenuStage.Customization;
        return isModePicked && Has(locked, Mode) ? "Mode" : null;
    }

    private static bool Has(string[] locked, string key) => key.Length > 0 && Array.IndexOf(locked, key) >= 0;
}

internal readonly record struct LobbyState(
    LobbyPhase Phase,
    int Round,
    MenuState HostMenu,
    RosterEntry[] Roster,
    string ActivityCode,
    uint Ride)
{
    public const int MaxRoster = 16;

    public void Write(ref PacketWriter packet)
    {
        packet.WriteByte((byte) Phase);
        packet.WriteInt32(Round);
        HostMenu.Write(ref packet);
        packet.WriteUInt16(Roster.Length);

        foreach (RosterEntry entry in Roster)
        {
            entry.Write(ref packet);
        }

        packet.WriteString(ActivityCode);
        packet.WriteUInt32(Ride);
    }

    public static LobbyState Read(ref PacketReader packet)
    {
        LobbyPhase phase = packet.ReadEnum<LobbyPhase>();

        int round = packet.ReadInt32();
        var hostMenu = MenuState.Read(ref packet);
        var roster = new RosterEntry[packet.ReadCount(MaxRoster)];

        for (var index = 0; index < roster.Length; index++)
        {
            roster[index] = RosterEntry.Read(ref packet);
        }

        return new LobbyState(phase, round, hostMenu, roster, packet.ReadString(), packet.ReadUInt32());
    }
}

internal readonly record struct InvitedMessage(SteamId FriendId) : IPacketMessage
{
    public PacketType Type => PacketType.Invited;

    public void Write(ref PacketWriter packet) => packet.WriteSteamId(FriendId);

    public static InvitedMessage Read(ref PacketReader packet) => new(packet.ReadSteamId());
}
