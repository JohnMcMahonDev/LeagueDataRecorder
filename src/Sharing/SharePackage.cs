using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace League_Data_Recorder;
[Flags]
internal enum ShareContents
{
    None = 0,
    Video = 1,
    Audio = 2,
    GameData = 4,
    Replay = 8
}

internal sealed record SharedFile(string Name, long Length, string Sha256, DateTime LastWriteUtc);
internal sealed record ShareManifest(int Version, string GameId, SharedFile[] Files);
internal sealed record GameShareLink(int Version, string DeviceId, string FolderId, string Title, string ManifestHash, long Bytes, DateTimeOffset Expires)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    internal string Encode() => "leaguerecorder://share/" + Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(this, Json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    internal static GameShareLink Parse(string value)
    {
        if (value.Length > 8192 || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != "leaguerecorder" || uri.Host != "share" || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0)
            throw new InvalidDataException("Paste a League Recorder game share link.");
        string payload = uri.AbsolutePath.TrimStart('/');
        if (!Regex.IsMatch(payload, "^[A-Za-z0-9_-]+$")) throw new InvalidDataException("Invalid share link encoding.");
        string encoded = payload.Replace('-', '+').Replace('_', '/');
        var link = JsonSerializer.Deserialize<GameShareLink>(Convert.FromBase64String(encoded.PadRight((encoded.Length + 3) / 4 * 4, '=')), Json)
            ?? throw new InvalidDataException("Empty share link.");
        if (link.Version is not (1 or 2) || !Regex.IsMatch(link.DeviceId ?? "", "^[A-Z2-7]{7}(-[A-Z2-7]{7}){7}$") ||
            !Regex.IsMatch(link.FolderId ?? "", "^ldr-[a-f0-9]{32}$") || !Regex.IsMatch(link.ManifestHash ?? "", "^[A-Fa-f0-9]{64}$") ||
            string.IsNullOrWhiteSpace(link.Title) || link.Title.Length > 120 || link.Title.Any(char.IsControl) || link.Bytes <= 0 || link.Bytes > 4_000_000_000_000L ||
            link.Expires <= DateTimeOffset.UtcNow || link.Expires > DateTimeOffset.UtcNow.AddDays(31))
            throw new InvalidDataException("This share link is invalid or expired. Ask for a new link.");
        return link;
    }
    internal string PairCode(string otherDevice)
    {
        string pair = string.Join("|", new[] { DeviceId, otherDevice }.Order(StringComparer.Ordinal)) + "|" + FolderId;
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pair)));
        return hash[..4] + " " + hash[4..8];
    }
}
internal static class SharePackage
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".json", ".mp4", ".wav", ".rttm", ".rofl", ".txt", ".png", ".jpg" };
    internal static bool SafeName(string name) => !string.IsNullOrEmpty(name) && name.Length <= 180 && name == Path.GetFileName(name) &&
        !name.Contains(':') && !name.Contains('\\') && !name.Contains('/') && name is not "." and not ".." &&
        !name.EndsWith(' ') && !name.EndsWith('.') && !name.Any(c => c < 32 || "<>\"|?*".Contains(c)) &&
        !Regex.IsMatch(name, "^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\\.|$)", RegexOptions.IgnoreCase);
    private static ShareContents FileContents(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".mp4" => ShareContents.Video,
        ".wav" => ShareContents.Audio,
        ".rofl" => ShareContents.Replay,
        _ => ShareContents.GameData
    };

    private static bool IsMediaTiming(string name, string id) =>
        name.Equals($"Game_{id}_MediaTiming.json", StringComparison.OrdinalIgnoreCase) ||
        name.Equals($"Game_{id}_ReviewTiming.json", StringComparison.OrdinalIgnoreCase);

    private static bool HasGameData(string prefix) =>
        File.Exists(prefix + "_ParsedGameData.json") && File.Exists(prefix + "_ParsedPostGameData.json");

    internal static ShareContents AvailableContents(string? folder)
    {
        if (folder is null || !Directory.Exists(folder)) return ShareContents.None;
        var match = Regex.Match(Path.GetFileName(folder), @"^Game_(-?\d+)_");
        if (!match.Success) return ShareContents.None;

        var available = HasGameData(Path.Combine(folder, "Game_" + match.Groups[1].Value))
            ? ShareContents.GameData : ShareContents.None;
        foreach (string path in Directory.EnumerateFiles(folder))
        {
            string name = Path.GetFileName(path);
            if (!SafeName(name)) continue;
            available |= FileContents(name) & ~ShareContents.GameData;
        }
        return available;
    }

    internal static async Task<(int Version, string Hash, long Bytes)> CreateAsync(string gameFolder, string destination,
        ShareContents contents, IProgress<string>? progress, CancellationToken ct)
    {
        var match = Regex.Match(Path.GetFileName(gameFolder), @"^Game_(-?\d+)_");
        if (!match.Success) throw new InvalidDataException("Select a saved game from history.");
        string id = match.Groups[1].Value;
        if (contents == ShareContents.None || (AvailableContents(gameFolder) & contents) != contents)
            throw new InvalidDataException("Select at least one available file type. Refresh Games if files have moved.");
        if ((File.GetAttributes(gameFolder) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Linked game folders cannot be shared.");
        bool includeGameData = contents.HasFlag(ShareContents.GameData);
        bool includeTiming = (contents & (ShareContents.Audio | ShareContents.Video)) != 0;

        Directory.CreateDirectory(Path.Combine(destination, "game"));
        var files = new List<SharedFile>();
        var sources = Directory.EnumerateFiles(gameFolder).ToDictionary(p => Path.GetFileName(p)!, p => p, StringComparer.OrdinalIgnoreCase);
        // Transcripts normally live beside Recordings, not inside the game.
        // Flatten this game's sidecars into the portable package; the existing
        // reader already supports game-local transcripts and their role/emotion files.
        var directory = new DirectoryInfo(gameFolder);
        if (includeGameData && directory.Parent?.Name.Equals("Recordings", StringComparison.OrdinalIgnoreCase) == true && directory.Parent.Parent is { } projectRoot)
        {
            foreach (string area in new[] { "Analysis", "Transcriptions" })
            {
                string sidecars = Path.Combine(projectRoot.FullName, area, directory.Name);
                if (!Directory.Exists(sidecars)) continue;
                if ((File.GetAttributes(sidecars) & FileAttributes.ReparsePoint) != 0 ||
                    (File.GetAttributes(Path.GetDirectoryName(sidecars)!) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Linked game sidecar folders cannot be shared.");
                foreach (string source in Directory.EnumerateFiles(sidecars)) sources.TryAdd(Path.GetFileName(source), source);
            }
        }
        foreach (string source in sources.Values.Order(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            string name = Path.GetFileName(source);
            bool timing = IsMediaTiming(name, id);
            if (!Extensions.Contains(Path.GetExtension(name)) || !SafeName(name) ||
                !(contents.HasFlag(FileContents(name)) || timing && includeTiming)) continue;
            if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked files cannot be shared.");
            if (files.Count >= 10000) throw new InvalidDataException("Too many files in this game.");
            progress?.Report("Preparing " + name + "…");
            // Opening without write sharing refuses active recordings/writers.
            await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, true);
            await using var output = new FileStream(Path.Combine(destination, "game", name), FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, true);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[128 * 1024]; int count; long length = 0;
            if (timing && !includeGameData && name.EndsWith("_MediaTiming.json", StringComparison.OrdinalIgnoreCase))
            {
                // Preserve the playback anchors without sharing capture errors or local filenames.
                byte[] clean = await SafeMediaTimingAsync(input, ct);
                await output.WriteAsync(clean, ct);
                hash.AppendData(clean);
                length = clean.Length;
            }
            else
            {
                while ((count = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, count), ct);
                    hash.AppendData(buffer, 0, count);
                    length += count;
                }
            }
            await output.FlushAsync(ct); output.Close();
            DateTime lastWrite = File.GetLastWriteTimeUtc(source);
            File.SetLastWriteTimeUtc(Path.Combine(destination, "game", name), lastWrite);
            files.Add(new(name, length, Convert.ToHexString(hash.GetHashAndReset()), lastWrite));
        }
        long bytes = files.Sum(f => f.Length);
        var packaged = files.Aggregate(ShareContents.None, (included, file) => included | FileContents(file.Name));
        if (bytes == 0 || (packaged & contents) != contents || includeGameData &&
            !HasGameData(Path.Combine(destination, "game", "Game_" + id)))
            throw new InvalidDataException("The selected files could not all be added to the share.");
        int version = includeGameData ? 1 : 2;
        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new ShareManifest(version, id, files.ToArray()), GameShareLink.Json);
        await File.WriteAllBytesAsync(Path.Combine(destination, "manifest.json"), manifest, ct);
        return (version, Convert.ToHexString(SHA256.HashData(manifest)), bytes);
    }

    private static async Task<byte[]> SafeMediaTimingAsync(Stream input, CancellationToken ct)
    {
        var result = new JsonObject();
        try
        {
            if (await JsonNode.ParseAsync(input, cancellationToken: ct) is JsonObject timing)
            {
                foreach (var (key, node) in timing)
                {
                    if (node is JsonValue value && value.GetValueKind() is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                        result.Add(key, value.DeepClone());
                }
                const string unverified = "Video timing cannot be verified:";
                if (timing["VideoTimingError"] is JsonValue error && error.TryGetValue<string>(out var text) &&
                    text.StartsWith(unverified, StringComparison.Ordinal))
                    result["VideoTimingError"] = unverified;
            }
        }
        catch (JsonException) { /* Saved timing is optional for media-only playback. */ }
        return JsonSerializer.SerializeToUtf8Bytes(result);
    }

    internal static async Task<string> ImportAsync(GameShareLink link, string inbox, string recordings, CancellationToken ct)
    {
        string manifestPath = Path.Combine(inbox, "manifest.json");
        if ((File.GetAttributes(inbox) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(manifestPath) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Linked manifest or inbox is not allowed.");
        if (new FileInfo(manifestPath).Length > 8_000_000) throw new InvalidDataException("Oversized game manifest.");
        byte[] bytes = await File.ReadAllBytesAsync(manifestPath, ct);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(link.ManifestHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The game manifest does not match the share link.");
        var manifest = JsonSerializer.Deserialize<ShareManifest>(bytes, GameShareLink.Json);
        if (manifest is null || manifest.Version is not (1 or 2) || manifest.Version != link.Version || !Regex.IsMatch(manifest.GameId ?? "", "^-?[0-9]{1,19}$") ||
            !long.TryParse(manifest.GameId, out long gameId) || gameId == 0 || manifest.Files is null || manifest.Files.Length is < 1 or > 10000)
            throw new InvalidDataException("Invalid game manifest.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase); long total = 0;
        foreach (var file in manifest.Files)
        {
            if (file is null || !SafeName(file.Name) || !Extensions.Contains(Path.GetExtension(file.Name)) || !names.Add(file.Name) || file.Length < 0 ||
                file.Length > link.Bytes || file.LastWriteUtc.Year < 1601 || !Regex.IsMatch(file.Sha256 ?? "", "^[A-Fa-f0-9]{64}$")) throw new InvalidDataException("Invalid game file entry.");
            total = checked(total + file.Length);
        }
        bool validContents = manifest.Version == 1
            ? names.Contains($"Game_{gameId}_ParsedGameData.json") && names.Contains($"Game_{gameId}_ParsedPostGameData.json")
            : names.Any(name => FileContents(name) != ShareContents.GameData) &&
                names.All(name => FileContents(name) != ShareContents.GameData || IsMediaTiming(name, manifest.GameId));
        if (total != link.Bytes || !validContents)
            throw new InvalidDataException("The shared files are incomplete.");
        // Deterministic destination makes retries idempotent. Publish a whole directory
        // atomically only after every file is copied and verified. Never sync this copy.
        Directory.CreateDirectory(recordings);
        string destination = Path.Combine(recordings, $"Game_{gameId}_shared-{link.FolderId[4..]}");
        if (Directory.Exists(destination)) return destination;
        string stage = Path.Combine(recordings, ".incoming-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            foreach (var file in manifest.Files)
            {
                ct.ThrowIfCancellationRequested();
                string source = Path.Combine(inbox, "game", file.Name);
                if ((File.GetAttributes(Path.Combine(inbox, "game")) & FileAttributes.ReparsePoint) != 0 ||
                    (File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0 || new FileInfo(source).Length != file.Length)
                    throw new InvalidDataException("Incomplete or linked game file: " + file.Name);
                await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, true);
                await using var output = new FileStream(Path.Combine(stage, file.Name), FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, true);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                byte[] buffer = new byte[128 * 1024]; int count; long length = 0;
                while ((count = await input.ReadAsync(buffer, ct)) > 0)
                { await output.WriteAsync(buffer.AsMemory(0, count), ct); hash.AppendData(buffer, 0, count); length += count; }
                if (length != file.Length || !Convert.ToHexString(hash.GetHashAndReset()).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Game file checksum failed: " + file.Name);
                await output.FlushAsync(ct); output.Close();
                File.SetLastWriteTimeUtc(Path.Combine(stage, file.Name), file.LastWriteUtc);
            }
            ct.ThrowIfCancellationRequested(); Directory.Move(stage, destination); return destination;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }
}
