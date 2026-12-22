using System.Text.Json;

namespace RustTune.Core;

/// <summary>Average frame of one benchmark run.</summary>
public sealed record Frame(double Fps, double GpuMs, double CpuMs);

/// <summary>
/// Results of Rust's own benchmark (console command client.benchmark), against the game's High preset.
/// Nothing here is estimated: a switch without a run simply has no number.
/// </summary>
public sealed class Measurements
{
    /// <summary>Two identical runs differ by about half a percent; anything below this is treated as "no difference".</summary>
    public const double NoisePercent = 1.5;

    public string Pc { get; init; } = "";
    public string Resolution { get; init; } = "";
    public string GameBuild { get; init; } = "";
    public string Date { get; init; } = "";
    public Frame Reference { get; init; } = new(0, 0, 0);
    public Dictionary<string, Frame> Runs { get; init; } = new();

    public static Measurements Parse(string json) =>
        JsonSerializer.Deserialize<Measurements>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
        ?? throw new InvalidDataException("empty measurements");

    /// <summary>FPS gain over the game's High preset in percent, or null when it was not measured.</summary>
    public double? GainPercent(string id) =>
        Runs.TryGetValue(id, out var f) && Reference.Fps > 0 ? (f.Fps / Reference.Fps - 1) * 100 : null;
}
