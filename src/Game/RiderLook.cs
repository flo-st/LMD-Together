using Il2Cpp;
using Il2CppMegagon.Downhill.SaveGame.Parameter;
using Il2CppMegagon.Downhill.Vehicle.Configuration;
using LmdTogether.Core;
using LmdTogether.Network;

namespace LmdTogether.Game;

internal readonly record struct RiderLook(
    int Vehicle,
    int VehicleSkin,
    int Body,
    int Outfit,
    int SkinColor,
    int Hair,
    int HairColor,
    int FacialHair,
    int FacialHairColor,
    int Helmet,
    int BackAccessory)
{
    public void Write(ref PacketWriter packet)
    {
        packet.WriteInt16(Vehicle);
        packet.WriteInt16(VehicleSkin);
        packet.WriteByte((byte) Body);
        packet.WriteInt16(Outfit);
        packet.WriteByte((byte) SkinColor);
        packet.WriteInt16(Hair);
        packet.WriteByte((byte) HairColor);
        packet.WriteInt16(FacialHair);
        packet.WriteByte((byte) FacialHairColor);
        packet.WriteInt16(Helmet);
        packet.WriteInt16(BackAccessory);
    }

    public static RiderLook Read(ref PacketReader packet) => new(
        packet.ReadInt16(),
        packet.ReadInt16(),
        packet.ReadByte(),
        packet.ReadInt16(),
        packet.ReadByte(),
        packet.ReadInt16(),
        packet.ReadByte(),
        packet.ReadInt16(),
        packet.ReadByte(),
        packet.ReadInt16(),
        packet.ReadInt16());

    public static RiderLook? ReadLocal() =>
        Safe.Read<RiderLook?>(() => ReadProfile() is { } profile ? FromProfile(profile) : null, null);

    private static PlayerProfileParameter.GamePropertiesSettings? ReadProfile() =>
        ObjectPublicOb1SePl1BoInInSePlUnique.field_Private_Static_ObjectPublicOb1SePl1BoInInSePlUnique_0?
            .field_Private_Object1PublicStObBo1UIObBoObBoObUnique_1_PlayerProfileParameter_0?
            .field_Private_T_0?
            .prop;

    private static RiderLook FromProfile(PlayerProfileParameter.GamePropertiesSettings profile)
    {
        int vehicle = profile.vhl;
        var vehicleSkin = 0;

        foreach (VehicleCustomizationSelection selection in profile.vSk)
        {
            if (selection.vehicleID == vehicle) vehicleSkin = selection.customizationID;
        }

        return new RiderLook(
            vehicle,
            vehicleSkin,
            (int) profile.ActiveBodyType,
            profile.ActiveRiderSkinID,
            profile.ActiveRiderSkinColor,
            (int) profile.ActiveRiderHair,
            profile.ActiveRiderHairColor,
            (int) profile.ActiveRiderFacialHair,
            profile.ActiveRiderFacialHairColor,
            (int) profile.ActiveRiderHelmet,
            (int) profile.ActiveRiderBackAccessory);
    }
}

internal readonly record struct LookMessage(RiderLook Look) : IPacketMessage
{
    public PacketType Type => PacketType.Look;

    public void Write(ref PacketWriter packet) => Look.Write(ref packet);

    public static LookMessage Read(ref PacketReader packet) => new(RiderLook.Read(ref packet));
}
