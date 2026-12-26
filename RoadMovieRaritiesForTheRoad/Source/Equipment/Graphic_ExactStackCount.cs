using UnityEngine;
using Verse;

namespace RoadMovie;

public class Graphic_ExactStackCount : Graphic_StackCount
{
    // The native graphic groups intermediate counts. These textures are ordered by individual count.
    public override Graphic SubGraphicFor(Thing thing) => subGraphics[Mathf.Clamp(thing.stackCount, 1, subGraphics.Length) - 1];

    public override Graphic GetColoredVersion(Shader shader, Color color, Color colorTwo) =>
        GraphicDatabase.Get(GetType(), path, shader, drawSize, color, colorTwo, data, null);
}
