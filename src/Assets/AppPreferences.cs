using System.Text.Json;

namespace League_Data_Recorder;

internal static class PreferenceFiles
{
    internal static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "League Data Recorder");
    internal static readonly string SettingsRoot = ProfileRoot(Root, Path.Combine(AppContext.BaseDirectory, "recorder.profile"));

    internal static string ProfileRoot(string root, string marker)
    {
        if (!File.Exists(marker)) return root;
        string id = File.ReadAllText(marker).Trim();
        if (id == "shared") return root;
        return Guid.TryParseExact(id, "N", out var key)
            ? Path.Combine(root, "Profiles", key.ToString("N"))
            : Path.Combine(root, "Profiles", "default");
    }

    // Keep recordings and their deletion protection independent of UI presets.
    internal static string PathFor(string filename) => Path.Combine(filename switch
    {
        "app-settings.json" or "transcription-settings.json" or "transcription-device.json" or
        "storage.json" or "opgg-region.json" or "player-settings.json" or "game-shares.json" or "development-targets.json" => SettingsRoot,
        _ => Root
    }, filename);
    internal static T Load<T>(string filename) where T : new() => File.Exists(PathFor(filename))
        ? JsonSerializer.Deserialize<T>(File.ReadAllText(PathFor(filename))) ?? new T() : new T();
    internal static void Save<T>(string filename, T value)
    {
        string path = PathFor(filename);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

internal sealed class AppPreferences
{
    public string ColorScheme { get; set; } = "Night court";
    public bool CompactTables { get; set; }
    public bool ShowDataBars { get; set; } = true;
    public string RecordingsFolder { get; set; } = "";
    public string AllyTeam { get; set; } = "Allies";
    public string EnemyTeam { get; set; } = "Enemies";
    public string GameType { get; set; } = GameTypes.Unspecified;
    public bool RecordVideo { get; set; } = true;
    public bool UseHardwareVideoEncoding { get; set; } = true;
    public VideoRenderingSettings Rendering { get; set; } = new();
    public bool RecordAudio { get; set; } = true;
    public string VoiceSource { get; set; } = "discord";
    public bool SaveReplay { get; set; } = true;
    public bool SaveRawData { get; set; } = true;
    public decimal PollingIntervalMs { get; set; } = 1000;
    public decimal GameExpirySeconds { get; set; } = 300;
}

internal sealed class VideoPlayerPreferences
{
    public double Rate { get; set; } = 1;
    public double Volume { get; set; } = .8;
    public bool Muted { get; set; }
    public bool Captions { get; set; } = true;
    public int PreviewCommsVersion { get; set; }
    public int TimelineFeaturesVersion { get; set; }
    public bool TimelinesVisible { get; set; }
    public string[] Timelines { get; set; } = ["fights", "calls", "objectives", "gold", "lanes", "outlook", "review"];
    internal void Validate()
    {
        if (TimelineFeaturesVersion < 1)
            Timelines = (Timelines ?? []).Concat(new[] { "lanes" }).Distinct().ToArray();
        if (TimelineFeaturesVersion < 2)
            Timelines = (Timelines ?? []).Append("review").Distinct().ToArray();
        TimelineFeaturesVersion = 2;
        // Migrate caption defaults once; preserve subsequent user choices.
        if (PreviewCommsVersion < 1) Captions = true;
        PreviewCommsVersion = 1;
        if (!new[] { .5, .75, 1, 1.25, 1.5, 2 }.Contains(Rate)) Rate = 1;
        Volume = double.IsFinite(Volume) ? Math.Clamp(Volume, 0, 1) : .8;
        Timelines = (Timelines ?? ["fights", "calls", "objectives", "gold", "lanes", "outlook", "review"])
            .Select(t => t == "valence" ? "outlook" : t)
            .Where(t => new[] { "fights", "calls", "objectives", "gold", "lanes", "outlook", "review" }.Contains(t)).Distinct().ToArray();
    }
}

internal static class GameTypes
{
    internal const string Unspecified = "Unspecified";
    internal static readonly string[] Suggestions = ["Scrim", "Tournament", "Ranked", "Normal", "Practice", "Other", Unspecified];
    internal static string Normalize(string? value)
    {
        string clean = RecordingTeamNames.Clean(value ?? "");
        return Suggestions.FirstOrDefault(t => t.Equals(clean, StringComparison.OrdinalIgnoreCase))
            ?? (clean.Length == 0 ? Unspecified : clean);
    }
}
