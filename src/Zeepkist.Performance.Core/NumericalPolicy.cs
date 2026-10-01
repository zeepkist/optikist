using System;
namespace ZeepCentraal.Optikist;

public struct NumericVector
{
    public float X, Y, Z;
    public NumericVector(float x, float y, float z) { X = x; Y = y; Z = z; }
}
public struct NumericPlane { public NumericVector Normal; public float Distance; }
public struct NumericBounds
{
    public NumericVector Center, Extents;
    public bool Matches(NumericBounds other) => Center.X == other.Center.X && Center.Y == other.Center.Y && Center.Z == other.Center.Z &&
        Extents.X == other.Extents.X && Extents.Y == other.Extents.Y && Extents.Z == other.Extents.Z;
}
public struct NumericViewer
{
    public NumericVector Position;
    public int Mask;
    public NumericPlane P0, P1, P2, P3, P4, P5;
    public NumericPlane Plane(int index)
    {
        switch (index) { case 0: return P0; case 1: return P1; case 2: return P2;
            case 3: return P3; case 4: return P4; default: return P5; }
    }
}
public enum NumericWork { Lod, Light, Occlusion }
public struct NumericCandidate
{
    public NumericWork Work;
    public NumericBounds Bounds;
    public int Id, Mask;
    public float Scale, Radius, Intensity, MinimumDistanceSquared;
    public bool Dynamic;
}
public struct NumericResult
{
    public int Id;
    public float Distance, Score;
    public uint Relevant, Near;
    public bool Uncertain;
}
public static class NumericalPolicy
{
    public static NumericResult Begin(NumericCandidate candidate)
        => new NumericResult { Id = candidate.Id, Distance = float.MaxValue };
    public static float SqrDistance(NumericVector point, NumericBounds bounds)
    {
        float x = Math.Max(0f, Math.Abs(point.X - bounds.Center.X) - bounds.Extents.X);
        float y = Math.Max(0f, Math.Abs(point.Y - bounds.Center.Y) - bounds.Extents.Y);
        float z = Math.Max(0f, Math.Abs(point.Z - bounds.Center.Z) - bounds.Extents.Z);
        return x * x + y * y + z * z;
    }
    public static float Distance(NumericVector a, NumericVector b)
    {
        float x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
        return (float)Math.Sqrt(x * x + y * y + z * z);
    }
    public static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool Finite(NumericVector v) => Finite(v.X) && Finite(v.Y) && Finite(v.Z);
    public static bool ValidBounds(NumericBounds bounds)
        => Finite(bounds.Center) && Finite(bounds.Extents) && bounds.Extents.X >= 0 && bounds.Extents.Y >= 0 && bounds.Extents.Z >= 0;
    public static bool Intersects(NumericBounds bounds, NumericViewer viewer, out bool uncertain)
    {
        uncertain = !ValidBounds(bounds);
        bool outside = false;
        for (int i = 0; i < 6; i++)
        {
            NumericPlane plane = viewer.Plane(i);
            if (!Finite(plane.Normal) || !Finite(plane.Distance)) { uncertain = true; continue; }
            float distance = plane.Normal.X * bounds.Center.X + plane.Normal.Y * bounds.Center.Y +
                plane.Normal.Z * bounds.Center.Z + plane.Distance;
            float radius = Math.Abs(plane.Normal.X) * bounds.Extents.X + Math.Abs(plane.Normal.Y) * bounds.Extents.Y + Math.Abs(plane.Normal.Z) * bounds.Extents.Z;
            if (!Finite(distance) || !Finite(radius)) { uncertain = true; continue; }
            float margin = distance + radius;
            float error = (Math.Abs(plane.Normal.X * bounds.Center.X) + Math.Abs(plane.Normal.Y * bounds.Center.Y) +
                Math.Abs(plane.Normal.Z * bounds.Center.Z) + Math.Abs(plane.Distance) + radius) * 0.000001f;
            if (Math.Abs(margin) <= error) uncertain = true;
            if (margin < 0f) outside = true;
        }
        return uncertain || !outside;
    }
    public static void Accumulate(ref NumericResult result, NumericCandidate candidate, NumericViewer viewer, int index)
    {
        uint bit = 1u << index;
        if (candidate.Work == NumericWork.Lod)
        {
            if (!ValidBounds(candidate.Bounds) || !Finite(viewer.Position) || candidate.Scale <= 0f || !Finite(candidate.Scale))
            { result.Uncertain = true; return; }
            NumericVector center = candidate.Bounds.Center, extents = candidate.Bounds.Extents, point = viewer.Position;
            bool contains = point.X >= center.X - extents.X && point.X <= center.X + extents.X &&
                point.Y >= center.Y - extents.Y && point.Y <= center.Y + extents.Y &&
                point.Z >= center.Z - extents.Z && point.Z <= center.Z + extents.Z;
            NumericVector closest = new NumericVector(
                center.X + Math.Max(-extents.X, Math.Min(extents.X, point.X - center.X)),
                center.Y + Math.Max(-extents.Y, Math.Min(extents.Y, point.Y - center.Y)),
                center.Z + Math.Max(-extents.Z, Math.Min(extents.Z, point.Z - center.Z)));
            float distance = contains ? 0f : Distance(closest, point) / candidate.Scale;
            if (distance < result.Distance) result.Distance = distance;
            return;
        }
        if ((candidate.Mask & viewer.Mask) == 0) return;
        bool intersects = Intersects(candidate.Bounds, viewer, out bool uncertain);
        uncertain |= !Finite(viewer.Position);
        result.Uncertain |= uncertain;
        if (!intersects && !uncertain) return;
        result.Relevant |= bit;
        if (candidate.Work == NumericWork.Occlusion)
        {
            if (uncertain || SqrDistance(viewer.Position, candidate.Bounds) < candidate.MinimumDistanceSquared) result.Near |= bit;
        }
        else
        {
            float distance = Math.Max(0f, Distance(viewer.Position, candidate.Bounds.Center) - candidate.Radius);
            result.Score = CustomLightBudgetSelector.MaxScore(result.Score,
                CustomLightBudgetSelector.CalculateInfluenceScore(candidate.Intensity, candidate.Radius, distance));
        }
    }
    public static void Finish(ref NumericResult result, NumericCandidate candidate)
    {
        if (candidate.Work == NumericWork.Lod && candidate.Dynamic) result.Distance *= 2f;
        // Uncertain occlusion can never supply evidence to hide a renderer.
        if (candidate.Work == NumericWork.Occlusion && result.Uncertain) result.Near |= result.Relevant;
    }
    public static NumericResult Evaluate(NumericCandidate candidate, NumericViewer[] viewers)
    {
        NumericResult result = Begin(candidate);
        for (int i = 0; i < viewers.Length; i++) Accumulate(ref result, candidate, viewers[i], i);
        Finish(ref result, candidate); return result;
    }
}
