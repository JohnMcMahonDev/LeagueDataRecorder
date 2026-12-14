using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace League_Data_Recorder;

internal sealed record ReadinessCheck(string Text, bool? Ready, string Detail);
internal sealed record RecordingReadiness(ReadinessCheck Voice, ReadinessCheck Microphone, ReadinessCheck Storage, VoiceAudioSource? Suggested)
{
    internal static RecordingReadiness Probe(string path, VoiceAudioSource selected)
    {
        ReadinessCheck mic, storage;
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var input = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            bool muted = input.AudioEndpointVolume.Mute;
            mic = new(muted ? "Muted" : input.FriendlyName, !muted, input.FriendlyName + " · Windows communications input");
        }
        catch (Exception ex) { mic = new("Unavailable", false, ex.Message); }
        try
        {
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException("Check the recording folder in Session setup.");
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!);
            double gb = drive.AvailableFreeSpace / 1073741824d;
            storage = new($"{gb:N1} GB free", gb >= 5, path + (gb < 5 ? " · Less than 5 GB available" : ""));
        }
        catch (Exception ex) { storage = new("Check folder", false, ex.Message); }

        var active = new HashSet<int>();
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var outputs = devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            foreach (var output in outputs)
            using (output)
            using (var sessions = output.AudioSessionManager.Sessions)
                for (int i = 0; i < sessions.Count; ++i)
                {
                    using var session = sessions[i];
                    if (session.State == AudioSessionState.AudioSessionStateActive) active.Add((int)session.GetProcessID);
                }
        }
        catch (Exception) { /* Older audio drivers may expose only the process. */ }
        var apps = new List<(VoiceAudioSource Source, bool Active, bool DiscordWindow)>();
        foreach (var source in VoiceAudioSource.Choices)
        {
            bool found = false, playing = false, visible = false;
            foreach (var exe in source.ProcessNames)
            {
                try
                {
                    foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
                    using (process)
                    {
                        found = true;
                        playing |= active.Contains(process.Id);
                        if (source.IsBrowser) visible |= process.MainWindowTitle.Contains("Discord", StringComparison.OrdinalIgnoreCase);
                    }
                }
                catch (Exception) { /* Process/window disappeared. */ }
            }
            if (found) apps.Add((source, playing, visible));
        }
        var best = apps.Where(a => !a.Source.IsBrowser || a.DiscordWindow)
            .OrderByDescending(a => a.Active).ThenByDescending(a => !a.Active && a.DiscordWindow).ThenBy(a => a.Source.IsBrowser).FirstOrDefault();
        var chosen = apps.FirstOrDefault(a => a.Source == selected);
        var suggested = best.Source != selected && (!chosen.Active || selected.IsBrowser && !chosen.DiscordWindow) ? best.Source : null;
        string message = chosen.Source == null ? "Source missing" :
            chosen.Active ? selected.IsBrowser ? "Browser audio active" : "Desktop audio active" : "Open · no active audio";
        var voice = new ReadinessCheck(message, chosen.Source == null ? false : chosen.Active ? true : null,
            selected.Label + " · Windows audio activity cannot verify voice-channel membership or isolate a browser tab.");
        return new(voice, mic, storage, suggested);
    }
}
