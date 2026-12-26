using SmashTools.Rendering;
using UnityEngine;
using Verse;

namespace RoadMovie;

[StaticConstructorOnStartup]
internal static class TankerHose
{
    private static readonly Material Shadow = Paint(30, 27, 24);
    private static readonly Material Rim = Paint(13, 15, 17);
    private static readonly Material Rubber = Paint(52, 59, 64);
    private static readonly Material Shine = Paint(102, 111, 113);
    private static readonly Material Steel = Paint(180, 186, 179);
    private static readonly Material Band = Paint(238, 167, 55);

    private static Material Paint(byte r, byte g, byte b) =>
        SolidColorMaterials.SimpleSolidColorMaterial(new Color32(r, g, b, 255));

    // Project the four hose sockets on each side of Pump.Valves through
    // the same orthographic cameras as trailers.py (0.8 cells per metre).
    internal static Vector3 Socket(in TransformData pose, Vector3 end, out Vector3 outward, out bool near)
    {
        var facing = pose.orientation;
        bool classic = facing.IsDiagonal && !RaritiesSettings.FullDiagonals;
        float yaw = classic ? (facing.AsAngle is 45f or 315f ? 0f : 180f) : facing.AsAngle;
        float height = yaw % 90f != 0f ? 1.515f : yaw % 180f == 0f ? 1.38f : 1.65f;
        float foreshorten = height / Mathf.Sqrt(1f + height * height);
        float sin = Mathf.Sin(yaw * Mathf.Deg2Rad), cos = Mathf.Cos(yaw * Mathf.Deg2Rad);
        var rotation = Quaternion.AngleAxis(facing.AsAngle - yaw + pose.rotation, Vector3.up);
        Vector3 right = rotation * new Vector3(cos, 0, -sin * foreshorten);
        Vector3 forward = rotation * new Vector3(sin, 0, cos * foreshorten);
        Vector3 offset = rotation * Vector3.back * (.024f * .8f / Mathf.Sqrt(1f + height * height));
        var center = pose.position.Yto0() + offset;
        float side = Vector3.Dot(end - center, right) >= 0f ? 1f : -1f;
        outward = side * right.normalized;
        near = side * sin > .1f;
        var bank = center + right * (side * 1.758f * .8f);
        float station = Vector3.Dot(bank - end, forward) / (forward.sqrMagnitude * .8f);
        int socket = Mathf.Clamp(Mathf.RoundToInt((station - 2.584f) / .613f), 0, 3);
        return bank - forward * ((2.584f + .613f * socket) * .8f);
    }

    internal static void Draw(in TransformData pose, IntVec3 target)
    {
        var end = target.ToVector3Shifted().Yto0();
        var start = Socket(in pose, end, out var outward, out bool near);
        var delta = end - start;
        float length = delta.magnitude;
        if (length < .06f) return;
        var normal = new Vector3(-delta.z, 0, delta.x) / length;
        if (Vector3.Dot(normal, outward) < 0f) normal = -normal;
        float slack = Mathf.Min(length * .145f, .82f);
        var first = start + outward * Mathf.Min(1.1f, length * .42f);
        var second = end - delta * .32f + normal * slack;
        float ground = pose.position.y - .12f;
        float top = pose.position.y + .09f;
        int steps = Mathf.Clamp(Mathf.CeilToInt(length * 2.6f), 6, 24);
        var previous = start;
        for (int i = 1; i <= steps; i++)
        {
            float t = i / (float)steps, u = 1f - t;
            var point = start * (u * u * u) + first * (3f * t * u * u) + second * (3f * t * t * u) + end * (t * t * t);
            var extend = (point - previous).normalized * .022f;
            var a = previous - extend;
            var b = point + extend;
            // The near coupling drops over the fender. The far bank and
            // the ground run are occluded by the body of the tanker.
            float layer = near && (previous - start).sqrMagnitude < .46f ? top : ground;
            var shadow = Vector3.back * .065f;
            GenDraw.DrawLineBetween(a + shadow, b + shadow, ground - .01f, Shadow, .186f);
            GenDraw.DrawLineBetween(a, b, layer, Rim, .18f);
            GenDraw.DrawLineBetween(a, b, layer + .005f, Rubber, .115f);
            var lip = Vector3.forward * .024f;
            GenDraw.DrawLineBetween(a + lip, b + lip, layer + .01f, Shine, .033f);
            previous = point;
        }
        float collar = Mathf.Min(.32f, length * .28f);
        Coupling(start, outward * collar, near ? top : ground);
        Coupling(end, (second - end).normalized * collar, ground);
    }

    private static void Coupling(Vector3 at, Vector3 along, float layer)
    {
        GenDraw.DrawLineBetween(at, at + along, layer + .02f, Rim, .25f);
        GenDraw.DrawLineBetween(at + along * .1f, at + along * .89f, layer + .025f, Steel, .19f);
        GenDraw.DrawLineBetween(at + along * .52f, at + along * .79f, layer + .03f, Band, .205f);
    }
}
