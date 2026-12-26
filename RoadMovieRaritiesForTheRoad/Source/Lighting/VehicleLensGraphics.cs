using SmashTools;
using SmashTools.Rendering;
using UnityEngine;
using Vehicles;
using Vehicles.Rendering;
using Verse;

#if STANDALONE_TRAILER_RENDERING
namespace RoadMovie.BuggyTrailers;
#else
namespace RoadMovie.Lighting;
#endif

internal static class VehicleLensGraphics
{
    internal static readonly string[] Directions = { "north", "east", "south", "west", "northEast", "southEast", "southWest", "northWest" };

    internal static int Layout(Graphic_Rgb graphic, Rot8 facing, in PreRenderResults plane)
    {
        if (facing.IsDiagonal)
        {
            Rot8 end = facing == Rot8.NorthEast || facing == Rot8.NorthWest ? Rot8.North : Rot8.South;
            if (ReferenceEquals(plane.material, graphic.MatAtFull(end))) return end.AsInt;
        }
        if (ReferenceEquals(plane.material, graphic.MatAtFull(facing))) return facing.AsInt;

        // Mounted vehicles can be drawn at a different orientation from their stored rotation.
        for (int i = 0; i < Directions.Length; i++)
            if (ReferenceEquals(plane.material, graphic.MatAtFull(new Rot8(i)))) return i;
        return facing.AsInt;
    }

    internal static void Draw(in PreRenderResults plane, Material material, float strength, ref MaterialPropertyBlock tint, int layer = 1)
    {
        if (strength <= 0f) return;
        Vector3 position = plane.position;
        position.y += layer * Altitudes.AltInc / GraphicDataLayered.SubLayerCount;
        tint ??= new MaterialPropertyBlock();
        tint.SetColor(ShaderPropertyIDs.Color, new Color(1f, 1f, 1f, strength));
        Graphics.DrawMesh(plane.mesh, position, plane.quaternion, material, 0, null, 0, tint);
    }
}
