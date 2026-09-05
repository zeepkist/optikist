using System;

namespace ZeepCentraal.ZeepkistPerformance;

internal static class FastLoadText
{
    // Optional I2 terms let translations use the same counter-aware width limit.
    // Missing terms retain the English label; catalog names use their existing terms.
    internal static string Format(string label)
    {
        // Boot precedes the localization scene. Do not force I2 resource loading during audio setup.
        if (!FastGameLoadRuntime.CatalogOwnershipActive) return FastLoadLabel.Fit(label);
        int separator = label.LastIndexOf(' ');
        string suffix = separator < 0 ? string.Empty : label.Substring(separator + 1);
        bool counter = suffix.Length > 0 && char.IsDigit(suffix[0]) &&
                       (suffix.IndexOf('/') >= 0 || suffix.EndsWith("%", StringComparison.Ordinal));
        string name = counter ? label.Substring(0, separator) : label;
        string? translated = I2.Loc.LocalizationManager.GetTranslation("Optikist/Loading/" + name);
        if (string.IsNullOrWhiteSpace(translated)) translated = name;
        return counter
            ? FastLoadLabel.Fit(translated!, FastLoadLabel.MaximumLength - suffix.Length - 1) + " " + suffix
            : FastLoadLabel.Fit(translated!);
    }
}
