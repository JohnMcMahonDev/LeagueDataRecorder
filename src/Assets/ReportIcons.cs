using System.Text;
using System.Text.Json;

namespace League_Data_Recorder;

internal static class ReportIcons
{
    private const string Png = "data:image/png;base64,";
    private static readonly Lazy<Dictionary<string, string>> Icons = new(() =>
    {
        using var stream = typeof(ReportIcons).Assembly.GetManifestResourceStream("VideoReview.objectives.json");
        return stream == null ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new();
    });

    private static readonly Lazy<byte[]> Script = new(() => Encoding.UTF8.GetBytes(
        "\"use strict\";\nconst objectiveIcons = " + JsonSerializer.Serialize(Icons.Value) + ";\n"));
    internal static byte[] PlayerScript => Script.Value;
    internal static string? Objective(string name) => Icons.Value.GetValueOrDefault(name switch
    {
        "Dragon" or "Dragons" or "Soul" => "dragon",
        "Towers" => "tower", "Inhibitors" => "inhibitor", _ => name.ToLowerInvariant()
    });

    internal static string Key(string name) => new(name.Where(char.IsLetterOrDigit).ToArray());

    // Only the local catalog supplies paths. A recording supplies a lookup key only.
    internal static string? Portrait(IReadOnlyDictionary<string, string>? portraits, string champion)
    {
        if (portraits == null || !portraits.TryGetValue(Key(champion), out var path)) return null;
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length is < 24 or > 1048576) return null;
            byte[] bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            if (!bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return null;
            return Png + Convert.ToBase64String(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    internal static Bitmap? Decode(string? data)
    {
        if (data == null || !data.StartsWith(Png, StringComparison.Ordinal)) return null;
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(data[Png.Length..]));
            using var original = Image.FromStream(stream);
            return new Bitmap(original);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or OutOfMemoryException or
            System.Runtime.InteropServices.ExternalException) { return null; }
    }
}
