namespace League_Data_Recorder;

public partial class Form1
{
    private readonly CheckBox analyzeAfterSave = new()
    {
        Text = "Transcribe and analyze after saving",
        AutoEllipsis = true, Dock = DockStyle.Fill, Margin = Padding.Empty,
        AccessibleName = "Automatically transcribe and analyze saved games"
    };
    private readonly Queue<(string Path, string Root)> analysisQueue = new();
    private bool drainingQueue;

    private void QueueSavedGame(string path)
    {
        if (!analyzeAfterSave.Checked || shuttingDownServices || transcribingGamePath == path ||
            analysisQueue.Any(x => x.Path == path)) return;
        analysisQueue.Enqueue((path, folderTextBox.Text.Trim()));
        AppendToLog($"Queued {Path.GetFileName(path)} for analysis.");
        if (!drainingQueue) TrackGameRead(AnalyzeSavedGamesAsync());
    }

    private async Task AnalyzeSavedGamesAsync()
    {
        drainingQueue = true;
        var token = backgroundServices.Token;
        try
        {
            await Task.Yield();
            while (analysisQueue.Count != 0 && !shuttingDownServices)
            {
                token.ThrowIfCancellationRequested();
                if (!analyzeAfterSave.Checked) { analysisQueue.Clear(); break; }
                if (transcribingGamePath != null || editingSpeakerRoles || deletingRecording || checkingAcceleration)
                {
                    await Task.Delay(400, token);
                    continue;
                }
                var (path, root) = analysisQueue.Dequeue();
                if (!File.Exists(path + "_DraftData.json")) continue;
                transcribingGamePath = path;
                string label = Path.GetFileName(path);
                try
                {
                    UpdateHistoryActions();
                    bool hasVoice = File.Exists(path + "_Audio.wav");
                    var options = hasVoice ? CreateUiTranscriptionOptions(path) : DeviceOptions() with { DownloadOnDemand = true };
                    bool calls = transcriptionSettings.CallDetectionEnabled;
                    IProgress<string> progress = new Progress<string>(message =>
                    {
                        if (shuttingDownServices || IsDisposed || Disposing) return;
                        AppendToLog($"{label} · {message}");
                        if (transcribingGamePath == path && GetSelectedRecording()?.Name == path)
                            SetTranscriptionStatus(message, MutedText);
                    });
                    string output = GetTranscriptOutputPath(path);
                    await Task.Run(async () =>
                    {
                        try
                        {
                            var stats = GameAnalysis.LoadRecording(path, root, token);
                            foreach (string warning in stats.Warnings) progress.Report(warning);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
                        {
                            progress.Report("Game stats unavailable. " + ex.Message);
                        }
                        if (!File.Exists(path + "_Audio.wav") &&
                            !TranscribeAudio.TranscriptCandidates(path, output).Any(File.Exists))
                        {
                            progress.Report("No voice recording to transcribe.");
                            return;
                        }
                        var result = await TranscribeAudio.ProcessRecordingAsync(path, output, options,
                            log: progress.Report, cancellationToken: token);
                        if (result.SpeakerRoleError != null) progress.Report(result.SpeakerRoleError);
                        var report = await CommsAnalysisCache.GetAsync(path, output,
                            () => Task.FromResult<TranscriptionResult?>(result.Transcript), calls, token);
                        progress.Report(report == null ? "Transcript saved. No timed calls available." : "Transcript and analysis saved.");
                    }, token);
                    if (!shuttingDownServices && !IsDisposed)
                    {
                        analysisStamp = null;
                        if (GetSelectedRecording()?.Name == path) SetTranscriptionStatus($"{label} · Processing complete", SuccessText);
                        if (tabControl1.SelectedTab == developmentPageTab || tabControl1.SelectedTab == analysisPageTab)
                            await RefreshAnalysisAsync();
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    if (!shuttingDownServices && !IsDisposed)
                    {
                        AppendToLog($"{label} · Automatic processing failed. {ex.Message}");
                        if (GetSelectedRecording()?.Name == path) SetTranscriptionStatus("Automatic processing failed. See log.", ErrorText);
                    }
                }
                finally
                {
                    transcribingGamePath = null;
                    if (!shuttingDownServices && !IsDisposed && !Disposing)
                    {
                        UpdateHistoryActions();
                        if (GetSelectedRecording()?.Name == path) _ = RefreshCommsAsync(GetSelectedRecording());
                    }
                }
            }
        }
        finally { drainingQueue = false; }
    }
}
