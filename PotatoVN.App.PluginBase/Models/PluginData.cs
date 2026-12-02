using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PotatoVN.App.PluginBase.Models;

public enum FavoriteStarStyle
{
    GlassCircle = 0,
    CornerFold = 1,
    SoftHaloStar = 2
}

internal sealed class FavoriteStarStyleConverter : JsonConverter<FavoriteStarStyle>
{
    public FavoriteStarStyleConverter() { }

    public override FavoriteStarStyle Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return reader.GetString() switch
            {
                nameof(FavoriteStarStyle.CornerFold) => FavoriteStarStyle.CornerFold,
                nameof(FavoriteStarStyle.SoftHaloStar) => FavoriteStarStyle.SoftHaloStar,
                _ => FavoriteStarStyle.GlassCircle
            };
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var number))
            return Normalize((FavoriteStarStyle)number);
        reader.Skip();
        return FavoriteStarStyle.GlassCircle;
    }

    public override void Write(Utf8JsonWriter writer, FavoriteStarStyle value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Normalize(value).ToString());

    private static FavoriteStarStyle Normalize(FavoriteStarStyle style) => style switch
    {
        FavoriteStarStyle.CornerFold or FavoriteStarStyle.SoftHaloStar => style,
        _ => FavoriteStarStyle.GlassCircle
    };
}

public sealed class PluginData
{
    public bool Enabled { get; set; } = true;
    public bool EnableGradient { get; set; } = true;
    internal const double MaxGlowBlurRadius = 20;
    internal const double DefaultGlowBlurRadius = 12;
    internal const double DefaultGlowIntensity = 0.85;
    public double BorderThickness { get; set; } = 0;
    public double FavoriteBorderThickness { get; set; } = 0;
    public double OuterGlowIntensity { get; set; } = DefaultGlowIntensity;
    public double OuterGlowBlurRadius { get; set; } = DefaultGlowBlurRadius;
    internal const double MaxBorderThickness = 3;
    public bool EnableHoverEffects { get; set; } = true;
    public bool ShowFavoriteStar { get; set; } = true;
    [JsonConverter(typeof(FavoriteStarStyleConverter))]
    public FavoriteStarStyle FavoriteStarStyle { get; set; } = FavoriteStarStyle.GlassCircle;
    public bool FilterFavoritesOnly { get; set; }

    public HighlightStyleConfig Playing { get; set; } = new("#0284C7", "#38BDF8");
    public HighlightStyleConfig Played { get; set; } = new("#16A34A", "#4ADE80");
    public HighlightStyleConfig WantToPlay { get; set; } = new("#7C3AED", "#C4B5FD");
    public HighlightStyleConfig Shelved { get; set; } = new("#475569", "#94A3B8");
    public HighlightStyleConfig Abandoned { get; set; } = new("#DC2626", "#FDA4AF");
    public HighlightStyleConfig Favorite { get; set; } = new("#D97706", "#FEF08A", middleColor: "#F5B700");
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
            data.BorderThickness = Bounded(data.BorderThickness, defaults.BorderThickness, 0, MaxBorderThickness);
            data.FavoriteBorderThickness = Bounded(data.FavoriteBorderThickness, defaults.FavoriteBorderThickness, 0, MaxBorderThickness);
            data.OuterGlowIntensity = Bounded(data.OuterGlowIntensity, defaults.OuterGlowIntensity, 0, 1);
            data.OuterGlowBlurRadius = Bounded(data.OuterGlowBlurRadius, defaults.OuterGlowBlurRadius, 0, MaxGlowBlurRadius);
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
