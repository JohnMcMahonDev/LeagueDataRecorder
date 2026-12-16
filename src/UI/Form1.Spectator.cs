using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League_Data_Recorder;

public partial class Form1
{
    private ComboBox recordingPerspective = null!;
    private ComboBox spectatorSide = null!;
    private NumericUpDown spectatorVoiceLead = null!;
    private IntPtr spectatorWindow;
    private double? spectatorWindowMissingAt;
    private double nextSpectatorIdCheck;
    private string? spectatorCoverage;

    private bool IsSpectating => currentSessionData?.spectatorAllyTeam is 100 or 200;

    private TableLayoutPanel CreateRecordingPerspectiveControls()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Margin = Padding.Empty };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        ComboBox Choice(string label, string[] values, int column)
        {
            var input = new DarkComboBox
            {
                Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList,
                AccessibleName = label, Margin = new Padding(0, 2, 6, 2), TabIndex = column
            };
            input.Items.AddRange(values);
            input.SelectedIndex = 0;
            panel.Controls.Add(AnalysisLabel(label), column, 0);
            panel.Controls.Add(input, column, 1);
            return input;
        }

        recordingPerspective = Choice("Record as", ["Player", "Spectator"], 0);
        spectatorSide = Choice("Allied side", ["Blue side", "Red side"], 1);
        spectatorSide.Enabled = false;
        spectatorVoiceLead = new NumericUpDown
        {
            Dock = DockStyle.Fill, Minimum = 0, Maximum = 600,
            AccessibleName = "Voice lead in seconds", TabIndex = 2, Margin = new Padding(0, 2, 6, 2),
            Enabled = false
        };
        panel.Controls.Add(AnalysisLabel("Voice lead (s)"), 2, 0);
        panel.Controls.Add(spectatorVoiceLead, 2, 1);
        historyToolTip.SetToolTip(spectatorVoiceLead,
            "Set this to the spectator delay only if voice comms come from players in the live match. Leave at 0 for no delay or comms from people watching the same feed.");
        recordingPerspective.SelectedIndexChanged += (_, _) =>
        {
            spectatorSide.Enabled = spectatorVoiceLead.Enabled = recordingPerspective.Enabled && recordingPerspective.SelectedIndex == 1;
            UpdateWorkspaceRecordingAction();
        };
        historyToolTip.SetToolTip(recordingPerspective, "Spectator recording follows the game window and the clock you see, including delayed games.");
        historyToolTip.SetToolTip(spectatorSide, "Choose which side should appear as your team in the recording and stats.");
        return panel;
    }

    private async Task PollSpectatorAsync(CancellationToken token)
    {
        IntPtr window = GetLeagueGameWindow();
        double now = MediaClock.NowSeconds;
        if (window != spectatorWindow)
        {
            if (phaseState == PhaseState.Game)
            {
                spectatorWindowMissingAt ??= now;
                if (window == IntPtr.Zero && now - spectatorWindowMissingAt < 2) return;
                await FinishSpectatorAsync(spectatorWindowMissingAt.Value);
            }
            spectatorWindow = window;
        }
        else if (phaseState != PhaseState.Game)
        {
            return;
        }
        spectatorWindowMissingAt = null;

        if (window == IntPtr.Zero) return;
        if (phaseState == PhaseState.Idle)
        {
            currentChampSelectData = new ChampSelectData { postGameDraft = true, endTime = DateTime.Now };
            spectatorCoverage = null;
            nextSpectatorIdCheck = 0;
            await BeginGame();
            AppendToLog("Spectator window detected. Recording follows your view and stops at the viewed game end or when the window closes.");
        }

        StartRecordingVideo();
        if (retryAudioRequested && !_recordApplicationAudio.isRecordingAudio)
        {
            retryAudioRequested = false;
            await TryAudioOperationAsync(StartRecordingAudio, "Could not start audio", retryStart: true);
        }

        var game = currentGameData!;
        double requestStarted = MediaClock.NowSeconds;
        var live = await _leagueApi.GetSpectatorFrameAsync(token);
        double requestFinished = MediaClock.NowSeconds;
        if (SpectatorCapture.GameTime(live) is null)
        {
            double playbackStarted = MediaClock.NowSeconds;
            var playback = SpectatorCapture.Json(await _leagueApi.GetPlaybackAsync(token));
            if (SpectatorCapture.PlaybackTime(playback) is > 0 and double viewedTime)
            {
                if (live is not null)
                {
                    var stats = live["gameData"] as JObject ?? new JObject();
                    stats["gameTime"] = viewedTime;
                    live["gameData"] = stats;
                    requestStarted = playbackStarted;
                    requestFinished = MediaClock.NowSeconds;
                }
                else
                    game.mediaTiming.ObserveGameStart(viewedTime, playbackStarted, MediaClock.NowSeconds);
            }
        }

        if (live is not null)
        {
            double? gameTime = SpectatorCapture.GameTime(live);
            double? prior = game.mediaTiming.PreviousGameTime;
            if (gameTime is null || prior is null || gameTime >= prior)
            {
                if (live["allPlayers"] is JArray { Count: > 0 }) game.lastSpectatorRoster = live;
                var end = SpectatorCapture.EndEvent(live);
                bool newEnd = end is not null && game.spectatorEndEvent is null;
                if (gameTime is null || prior != gameTime || game.frames.Count == 0 || newEnd)
                {
                    string json = live.ToString(Formatting.None);
                    if (game.frames.Count == 0 || game.frames[^1] != json) game.frames.Add(json);
                }
                if (gameTime.HasValue) game.mediaTiming.ObserveLiveFrame(live, requestStarted, requestFinished, spectating: true);
                if (game.mediaTiming.GameEndClockSeconds.HasValue && end is not null) game.spectatorEndEvent = end;
            }
            string coverage = SpectatorCapture.Coverage(live);
            if (coverage != spectatorCoverage)
            {
                spectatorCoverage = coverage;
                AppendToLog(coverage);
            }
        }
        else if (spectatorCoverage is null)
            AppendToLog(spectatorCoverage = "Waiting for spectator stats. Media recording continues if the game feed is unavailable.");

        if (game.gameId is null && now >= nextSpectatorIdCheck)
        {
            nextSpectatorIdCheck = now + 5;
            long? id = SpectatorCapture.MatchId(live) ?? await _leagueClientApi.GetSpectatedGameIdAsync(token);
            if (id.HasValue && currentSessionData?.gameRecords.Any(record => record.gameData.gameId == id) != true)
            {
                game.gameId = id;
                UpdateGameID();
            }
        }

        if (game.spectatorEndEvent is not null)
            await FinishSpectatorAsync(requestFinished);
        UpdateStatusLabel();
    }

    private async Task FinishSpectatorAsync(double endClock)
    {
        if (phaseState != PhaseState.Game || currentGameData is not { } game) return;
        game.mediaTiming.MarkGameEnded(endClock, "Spectator capture stopped");
        await EndGame();
        game.mediaTiming.GameDurationSeconds ??= game.mediaTiming.VideoDurationSeconds ??
            Math.Max(0, (game.endTime - game.startTime).TotalSeconds);
        BeginPostGame();

        if (game.frames.Count == 0 && game.PendingAudio is null && game.PendingVideo is null &&
            (game.gameId is not long existing || !File.Exists(GetGamePath(existing, createDirectory: false) + "_Audio.wav") &&
                !File.Exists(GetGamePath(existing, createDirectory: false) + "_Video.mp4")))
        {
            AppendToLog("The spectator window closed before media or match data could be saved.");
            phaseState = PhaseState.Idle;
            ResetGameState();
            return;
        }

        string? eog = null;
        if (game.gameId is long id)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try
            {
                Task<string?> postTask = _leagueClientApi.GetSpectatorEndOfGameAsync(timeout.Token);
                Task<string?> detailsTask = _leagueClientApi.GetMatchDetailsAsync(id, timeout.Token);
                await Task.WhenAll(postTask, detailsTask);
                eog = await postTask;
                string? details = await detailsTask;
                if (details is not null && MatchTimelineStore.ValidJson(details, id, timeline: false))
                    game.spectatorMatchDetails = details;
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        }
        else
        {
            // Negative IDs identify local captures with no Riot match ID.
            game.gameId = -DateTime.UtcNow.Ticks;
        }

        var champions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (championCatalog is { IsCompletedSuccessfully: true } catalog)
        {
            try
            {
                champions = await Task.Run(() => LoadChampionCatalog(catalog.Result).ToDictionary(
                    entry => entry.Value.Id, entry => entry.Key, StringComparer.OrdinalIgnoreCase));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
            { AppendToLog("Spectator draft champion IDs could not be loaded: " + ex.Message); }
        }
        currentPostGameData!.postGameData = SpectatorCapture.BuildPost(game, eog, game.spectatorMatchDetails, champions);
        var post = SpectatorCapture.Json(currentPostGameData.postGameData);
        AppendToLog($"Saved spectator data source: {post?["statsSource"]}." +
            (post?.Value<bool>("partialStats") == true ? " Some final stats are unavailable." : ""));
        await FinalizeGameAsync();
    }
}
