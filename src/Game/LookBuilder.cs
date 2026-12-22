using Il2Cpp;
using Il2CppMegagon.Downhill.Config;
using Il2CppMegagon.Downhill.Rider;
using Il2CppMegagon.Downhill.Vehicle.Configuration;
using LmdTogether.Core;
using UnityEngine;
using BikeFactory = Il2Cpp.ObjectPublicLi1CoHaFaHeBaSiReSiUnique;
using Meshes = Il2CppSystem.Collections.Generic.List<Il2CppMegagon.Framework.Graphics.ColorizedMesh>;
using Object = UnityEngine.Object;

namespace LmdTogether.Game;

internal sealed record BuiltLook(GameObject Bike, GameObject? Ragdoll)
{
    public void Destroy()
    {
        if (Ragdoll != null) Object.DestroyImmediate(Ragdoll);
        Object.DestroyImmediate(Bike);
    }
}

internal static class LookBuilder
{
    private const string BuiltName = "TogetherLookSource";

    private static VehicleConfigurationDatabase? VehicleDatabase =>
        Safe.Read(() => GameConfig.ActiveConfig.vehicleDB, null);

    private static RiderSkinConfigurationDatabase? OutfitDatabase =>
        Safe.Read(() => GameConfig.ActiveConfig.riderDB, null);

    public static BuiltLook? Build(RiderLook look)
    {
        try
        {
            ObjectPublicObObObObUnique? game =
                ObjectPublicObObObObUnique.field_Private_Static_ObjectPublicObObObObUnique_0;
            BikeFactory? factory = game?.field_Private_ObjectPublicLi1CoHaFaHeBaSiReSiUnique_0;
            VehicleConfiguration? vehicle = FindVehicle(look.Vehicle);
            RiderSkinConfiguration? outfit = FindOutfit(look.Outfit);
            if (factory == null || vehicle == null || outfit == null) return null;

            var hair = (HairType) look.Hair;
            var facialHair = (FacialHairType) look.FacialHair;
            var helmet = (HelmetType) look.Helmet;
            int vehicleSkin = ValidSkin(vehicle, look.VehicleSkin);
            Meshes bikeMeshes = vehicle.Method_Public_List_1_ColorizedMesh_Int32_0(vehicleSkin);
            Meshes riderMeshes =
                outfit.Method_Public_List_1_ColorizedMesh_BodyType_HairType_FacialHairType_HelmetType_0(
                    (BodyType) look.Body, hair, facialHair, helmet);

            var saved = FactoryState.Read(factory);

            try
            {
                return BuildWith(factory, bikeMeshes, riderMeshes, look, hair, facialHair, helmet);
            }
            finally
            {
                saved.Restore(factory);
            }
        }
        catch (Exception error)
        {
            Log.Failure("Building look", error);
            return null;
        }
    }

    private static BuiltLook? BuildWith(
        BikeFactory factory,
        Meshes bikeMeshes,
        Meshes riderMeshes,
        RiderLook look,
        HairType hair,
        FacialHairType facialHair,
        HelmetType helmet)
    {
        GameObject bike = factory
            .Method_Public_GameObject_List_1_ColorizedMesh_List_1_ColorizedMesh_Int32_Int32_Int32_HairType_FacialHairType_HelmetType_BackAccessoryType_PDM_0(
                bikeMeshes,
                riderMeshes,
                look.SkinColor,
                look.HairColor,
                look.FacialHairColor,
                hair,
                facialHair,
                helmet,
                (BackAccessoryType) look.BackAccessory);
        if (bike == null) return null;

        bike.name = BuiltName;
        SkinnedMeshRenderer? mergedMesh = LocalRider.FindRiderMesh(bike);
        GameObject? ragdoll = mergedMesh != null
            ? factory.Method_Private_GameObject_Boolean_SkinnedMeshRenderer_0(true, mergedMesh)
            : null;
        if (ragdoll != null) ragdoll.name = BuiltName;

        return new BuiltLook(bike, ragdoll);
    }

    private static VehicleConfiguration? FindVehicle(int id) =>
        VehicleDatabase is { } database ? database.Method_Public_VehicleConfiguration_Int32_0(id) : null;

    private static RiderSkinConfiguration? FindOutfit(int id) =>
        OutfitDatabase is { } database ? database.Method_Public_RiderSkinConfiguration_Int32_Boolean_0(id, true) : null;

    private static int ValidSkin(VehicleConfiguration vehicle, int skin)
    {
        foreach (VehicleCustomizationVariant? variant in vehicle.m_vehicleCustomizationVariants)
        {
            if (variant.ID == skin) return skin;
        }

        return vehicle.defaultVariant != null ? vehicle.defaultVariant.ID : skin;
    }

    private readonly record struct FactoryState(
        Meshes Meshes,
        HairType Hair,
        FacialHairType FacialHair,
        HelmetType Helmet,
        BackAccessoryType BackAccessory,
        float First,
        float Second,
        float Third,
        Il2CppSystem.Collections.Generic.List<Renderer> Renderers)
    {
        public static FactoryState Read(BikeFactory factory) => new(
            factory.field_Private_List_1_ColorizedMesh_0,
            factory.field_Private_HairType_0,
            factory.field_Private_FacialHairType_0,
            factory.field_Private_HelmetType_0,
            factory.field_Private_BackAccessoryType_0,
            factory.field_Private_Single_0,
            factory.field_Private_Single_1,
            factory.field_Private_Single_2,
            factory.field_Private_List_1_Renderer_0);

        public void Restore(BikeFactory factory)
        {
            factory.field_Private_List_1_ColorizedMesh_0 = Meshes;
            factory.field_Private_HairType_0 = Hair;
            factory.field_Private_FacialHairType_0 = FacialHair;
            factory.field_Private_HelmetType_0 = Helmet;
            factory.field_Private_BackAccessoryType_0 = BackAccessory;
            factory.field_Private_Single_0 = First;
            factory.field_Private_Single_1 = Second;
            factory.field_Private_Single_2 = Third;
            factory.field_Private_List_1_Renderer_0 = Renderers;
        }
    }
}
