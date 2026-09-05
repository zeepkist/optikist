namespace ZeepCentraal.ZeepkistPerformance;

internal static class FastLoadText
{
    // These labels are mod-owned text, not terms in the game's I2 catalog.
    // Looking up invented terms returns a non-empty "Missing translation" marker.
    internal static string Format(string label) => FastLoadLabel.Fit(label);
}
