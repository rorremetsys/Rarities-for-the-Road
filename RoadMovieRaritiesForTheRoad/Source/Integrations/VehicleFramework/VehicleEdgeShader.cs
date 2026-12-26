using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Vehicles;
using Verse;

namespace RoadMovie.Integrations;

[DefOf]
internal static class VehicleEdgeShaders
{
    public static ShaderTypeDef RM_VehiclePattern;
    public static ShaderTypeDef RM_VehicleRGB;

    static VehicleEdgeShaders() => DefOfHelper.EnsureInitializedInCtor(typeof(VehicleEdgeShaders));
}

// VF owns the material pool, including its separate UI materials. It restores the
// stock shader on every repaint. Replace only the map shader after that update.
[HarmonyPatch(typeof(RGBMaterialPool), nameof(RGBMaterialPool.SetProperties))]
internal static class VehicleEdgeShader
{
    private static Shader pattern;
    private static Shader rgb;

    // VF 1.7.2571 (260e98b) switched patterns to untransformed mesh UVs.
    private static readonly bool LocalPatternUV = Version.TryParse(VehicleMod.metaData.ModVersion.Split(' ')[0], out var version)
        && version >= new Version(1, 7, 2571);
    private static readonly int LocalUV = Shader.PropertyToID("_RM_LocalUV");

    private static void Postfix(IMaterialCacheTarget target)
    {
        string path = target switch
        {
            VehiclePawn pawn => (pawn.Retexture?.graphicData ?? pawn.VehicleDef.graphicData)?.texPath,
            VehicleDef def => def.graphicData?.texPath,
            GraphicOverlay overlay => overlay.data?.graphicData?.texPath,
            VehicleTurret turret => turret.def?.graphicData?.texPath,
            VehicleTurret.TurretDrawData layer => layer.graphicData?.texPath,
            _ => null
        };
        if (!VehicleDiagonalGraphics.IsProjectTexture(path) || RGBMaterialPool.GetAll(target) is not { Length: > 0 } materials)
            return;

        var original = materials[0].shader;
        Shader replacement;
        if (original == VehicleShaderTypeDefOf.CutoutComplexPattern.Shader)
            replacement = pattern ??= VehicleEdgeShaders.RM_VehiclePattern.Shader;
        else if (original == VehicleShaderTypeDefOf.CutoutComplexRGB.Shader)
            replacement = rgb ??= VehicleEdgeShaders.RM_VehicleRGB.Shader;
        else
            return;

        foreach (var material in materials)
        {
            material.shader = replacement;
            if (replacement == pattern && LocalPatternUV) material.SetFloat(LocalUV, 1f);
        }
    }

    // Graphic.Shader returns MatSingle.shader. Keep VF's own checks and user
    // settings authoritative when it queries the material for mask support.
    [HarmonyPatch]
    private static class MaskSupport
    {
        // The containing class is marked obsolete in VF 1.7, but the renderer
        // still uses this method for portraits, repainting and turret layers.
        private static MethodBase TargetMethod() => AccessTools.Method("Vehicles.AssetBundleDatabase:SupportsRGBMaskTex");

        private static void Prefix(ref Shader shader)
        {
            if (shader is null) return;
            if (ReferenceEquals(shader, pattern)) shader = VehicleShaderTypeDefOf.CutoutComplexPattern.Shader;
            else if (ReferenceEquals(shader, rgb)) shader = VehicleShaderTypeDefOf.CutoutComplexRGB.Shader;
        }
    }
}
