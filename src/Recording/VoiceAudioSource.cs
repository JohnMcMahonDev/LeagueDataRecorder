using System.Management;

namespace League_Data_Recorder;

internal sealed record VoiceAudioSource(string Id, string Label, string[] ProcessNames, bool IsBrowser = false)
{
    internal static readonly VoiceAudioSource[] Choices =
    [
        new("discord", "Discord desktop", ["Discord.exe", "DiscordPTB.exe", "DiscordCanary.exe"]),
        new("chrome", "Discord web · Google Chrome", ["chrome.exe"], true),
        new("edge", "Discord web · Microsoft Edge", ["msedge.exe"], true),
        new("firefox", "Discord web · Firefox", ["firefox.exe"], true),
        new("brave", "Discord web · Brave", ["brave.exe"], true),
        new("opera", "Discord web · Opera / Opera GX", ["opera.exe"], true),
        new("vivaldi", "Discord web · Vivaldi", ["vivaldi.exe"], true),
    ];

    internal static VoiceAudioSource FromId(string? id) =>
        Choices.FirstOrDefault(source => source.Id == id) ?? Choices[0];

    internal string Instructions => IsBrowser
        ? "Open Discord and join voice in the selected browser before the game starts. All audio from that browser, including other tabs, is recorded with your microphone. Keep the browser open during recording."
        : "Records Discord desktop audio and your microphone. For Discord in a browser, select a Discord web source.";

    internal string MissingMessage => IsBrowser
        ? $"{Label}: browser not found. Open Discord in the selected browser and join voice before the game starts, or choose the browser you are using in Session setup > Voice source."
        : "Discord desktop not found. Open the Discord app, or select a Discord web browser in Session setup > Voice source.";

    public override string ToString() => Label;

    internal int[] FindRootProcessIds()
    {
        var parents = new Dictionary<int, int>();
        // Names come only from the fixed catalog above, never from user text.
        string filter = string.Join(" OR ", ProcessNames.Select(name => $"Name = '{name}'"));
        using var searcher = new ManagementObjectSearcher(
            "SELECT ProcessId, ParentProcessId FROM Win32_Process WHERE " + filter);
        using var results = searcher.Get();
        foreach (ManagementObject process in results)
        {
            using (process)
                parents[checked((int)(uint)process["ProcessId"])] =
                    checked((int)(uint)process["ParentProcessId"]);
        }
        return SelectRoots(parents);
    }

    // Capture every independent instance/profile, but only its root. Browser audio
    // often lives in a child utility process shared by several tabs. Capturing a
    // tab/window PID can miss voice; capturing root AND children duplicates it.
    internal static int[] SelectRoots(IReadOnlyDictionary<int, int> parents) => parents
        .Where(process => !parents.ContainsKey(process.Value))
        .Select(process => process.Key).Order().ToArray();
}
