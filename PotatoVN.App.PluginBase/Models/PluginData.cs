using System;
using System.Collections.Generic;
using System.Text.Json;

namespace PotatoVN.App.PluginBase.Models;

public sealed class PluginData
{
    public bool Enabled { get; set; } = true;
    public bool EnableGradient { get; set; } = true;
    public double BorderThickness { get; set; } = 2;
    public double FavoriteBorderThickness { get; set; } = 3;
    public double InnerGlowIntensity { get; set; } = 0.35;
    public bool ShowFavoriteStar { get; set; } = true;
    public bool FilterFavoritesOnly { get; set; }
    public bool ShowFavoriteSidebarButton { get; set; }

    public HighlightStyleConfig Playing { get; set; } = new("#38BDF8", "#0284C7");
    public HighlightStyleConfig Played { get; set; } = new("#4ADE80", "#16A34A");
    public HighlightStyleConfig WantToPlay { get; set; } = new("#FEF08A", "#EAB308");
    public HighlightStyleConfig Shelved { get; set; } = new("#FDBA74", "#EA580C");
    public HighlightStyleConfig Abandoned { get; set; } = new("#FB7185", "#DC2626");
    public HighlightStyleConfig Favorite { get; set; } = new("#FFF3B0", "#C87500", "#F5B700");
    public HashSet<Guid> FavoriteGameUuids { get; set; } = [];

    internal static PluginData FromJson(string? json, out bool recoveredFromInvalidJson)
    {
        recoveredFromInvalidJson = false;
        if (string.IsNullOrWhiteSpace(json)) return new PluginData();
        try
        {
            var data = JsonSerializer.Deserialize<PluginData>(json);
            if (data is null) return new PluginData();

            var defaults = new PluginData();
            data.BorderThickness = Bounded(data.BorderThickness, defaults.BorderThickness, 1, 8);
            data.FavoriteBorderThickness = Bounded(data.FavoriteBorderThickness, defaults.FavoriteBorderThickness, 1, 8);
            data.InnerGlowIntensity = Bounded(data.InnerGlowIntensity, defaults.InnerGlowIntensity, 0, 1);
            data.Playing = HighlightStyleConfig.Normalize(data.Playing, defaults.Playing);
            data.Played = HighlightStyleConfig.Normalize(data.Played, defaults.Played);
            data.WantToPlay = HighlightStyleConfig.Normalize(data.WantToPlay, defaults.WantToPlay);
            data.Shelved = HighlightStyleConfig.Normalize(data.Shelved, defaults.Shelved);
            data.Abandoned = HighlightStyleConfig.Normalize(data.Abandoned, defaults.Abandoned);
            data.Favorite = HighlightStyleConfig.Normalize(data.Favorite, defaults.Favorite);
            data.FavoriteGameUuids ??= [];
            data.FavoriteGameUuids.Remove(Guid.Empty);
            return data;
        }
        catch (JsonException)
        {
            recoveredFromInvalidJson = true;
            return new PluginData();
        }
    }

    private static double Bounded(double value, double fallback, double min, double max) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}

public sealed class HighlightStyleConfig
{
    public bool Enabled { get; set; } = true;
    public string StartColor { get; set; } = string.Empty;
    public string EndColor { get; set; } = string.Empty;
    public string? MiddleColor { get; set; }

    public HighlightStyleConfig() { }

    internal HighlightStyleConfig(string startColor, string endColor, string? middleColor = null)
    {
        StartColor = startColor;
        EndColor = endColor;
        MiddleColor = middleColor;
    }

    internal static HighlightStyleConfig Normalize(HighlightStyleConfig? style, HighlightStyleConfig defaults)
    {
        if (style is null) return defaults;
        style.StartColor = TryNormalizeHex(style.StartColor, out var start) ? start : defaults.StartColor;
        style.EndColor = TryNormalizeHex(style.EndColor, out var end) ? end : defaults.EndColor;
        style.MiddleColor = defaults.MiddleColor is null ? null :
            TryNormalizeHex(style.MiddleColor, out var middle) ? middle : defaults.MiddleColor;
        return style;
    }

    internal static bool TryNormalizeHex(string? text, out string normalized)
    {
        normalized = string.Empty;
        text = text?.Trim();
        if (text is not { Length: 7 } || text[0] != '#') return false;
        for (var i = 1; i < text.Length; i++)
            if (!Uri.IsHexDigit(text[i])) return false;
        normalized = text.ToUpperInvariant();
        return true;
    }
}
