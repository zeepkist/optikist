namespace ZeepCentraal.Optikist;

internal static class FastLoadText
{
    // These labels are mod-owned text, not terms in the game's I2 catalog.
    // Looking up invented terms returns a non-empty "Missing translation" marker.
    internal static string Format(string label) => FastLoadLabel.Fit(label);

    internal static FastLoadProgressEvent ForRows(FastLoadProgressEventKind kind,
        FastLoadStage stage, int current, int total, string label)
    {
        // ScaleSegment rounds weighted progress. It can reach its end while the last
        // few items are still running. Count emits a counter only for unfinished work.
        bool unfinishedCounter = total > 0 && label.IndexOf(" (", System.StringComparison.Ordinal) >= 0;
        return new FastLoadProgressEvent(kind, stage, unfinishedCounter ? 0 : current,
            unfinishedCounter ? 1 : total, StageLabel(stage, label));
    }

    internal static string StageLabel(FastLoadStage stage, string label)
    {
        // Counters are formatted at their source. Diagnostics retain the full work description.
        if (label.Length == 0 || label.IndexOf(" (", System.StringComparison.Ordinal) >= 0)
            return FastLoadLabel.Fit(label);
        switch (stage)
        {
            case FastLoadStage.Discovery: return "Discovery";
            case FastLoadStage.StartupData: return "Folders";
            case FastLoadStage.Backups: return "Backups";
            case FastLoadStage.Progression: return "Progression";
            case FastLoadStage.Replays: return "Replays";
            case FastLoadStage.Cosmetics: return "Cosmetics";
            case FastLoadStage.Adventure: return "Adventure";
            case FastLoadStage.Steam: return "Steam";
            case FastLoadStage.CatalogAcquisition: return "Metadata";
            case FastLoadStage.CatalogRegistration: return "Catalog";
            case FastLoadStage.Finalization: return "Saving";
            default: return "Loading";
        }
    }
}
