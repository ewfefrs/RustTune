namespace RustTune.Core;

/// <summary>The real Steam and Windows settings of this PC.</summary>
public sealed class OutsideSettings(string gameDir, string? steamConfig, BackupService backups) : IOutsideSettings
{
    private readonly string _exe = Path.Combine(gameDir, "RustClient.exe");

    public string? LaunchOptions
    {
        get
        {
            try { return steamConfig is null ? null : Core.LaunchOptions.ReadFile(steamConfig) ?? ""; }
            catch (Exception e) when (e is IOException or InvalidDataException or FormatException or UnauthorizedAccessException) { return null; }
        }
    }

    public string? PowerPlan => SystemInspector.ActivePowerPlan();
    public string GpuPreference => SystemInspector.GpuPreferenceOf(_exe) ?? "";
    public bool CanWriteLaunchOptions => steamConfig is not null && !ProcessGuard.IsSteamRunning();

    public void SetLaunchOptions(string value)
    {
        if (steamConfig is not null) Core.LaunchOptions.UpdateFile(steamConfig, _ => value, backups);
    }

    public void SetPowerPlan(string guid) => SystemInspector.SetPowerPlan(guid);
    public void SetGpuPreference(string value) => SystemInspector.SetGpuPreferenceOf(_exe, value);
}
