using System.Diagnostics;
using System.Text.Json;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace League_Data_Recorder;

public partial class Form1
{
    private void InitializeRuntimeAppearance()
    {
        tabControl1.UseRuntimeNavigation();
        recordingActionsMenu.Renderer = new DarkMenuRenderer();
        recordingActionsMenu.ShowImageMargin = false;
        AppTheme.StyleToolTip(historyToolTip);
        UpdateNavigation();
    }

    private void recordingNavButton_Click(object? sender, EventArgs e) =>
        tabControl1.SelectedTab = recordingPageTab;

    private void historyNavButton_Click(object? sender, EventArgs e) =>
        tabControl1.SelectedTab = historyPageTab;

    private void devicesNavButton_Click(object? sender, EventArgs e) =>
        tabControl1.SelectedTab = devicesPageTab;

    private void tabControl1_SelectedIndexChanged(object? sender, EventArgs e)
    {
        videoReview?.Pause();
        UpdateNavigation();
    }

    private void moreActionsButton_Click(object? sender, EventArgs e) =>
        recordingActionsMenu.Show(moreActionsButton, new Point(0, moreActionsButton.Height));

    private void Form1_HandleCreated(object? sender, EventArgs e)
    {
        if (!IsDesignerHosted) AppTheme.ApplyNative(this);
    }

    private void UpdateNavigation()
    {
        foreach (
            var (button, page) in new[]
            {
                (recordingNavButton, recordingPageTab),
                (historyNavButton, historyPageTab),
                (analysisNavButton, analysisPageTab),
                (devicesNavButton, devicesPageTab),
            }
        )
        {
            StyleMainNavigation(button, tabControl1.SelectedTab == page);
        }
    }

    private static void StyleMainNavigation(DarkButton button, bool selected)
    {
        button.NavigationSelected = selected;
        button.BackColor = selected ? AppTheme.Selection : AppTheme.Raised;
        button.ForeColor = selected ? AppTheme.Accent : AppTheme.Text;
        button.FlatAppearance.BorderSize = selected ? 1 : 0;
    }

    private int? historyStamp;
    private int historyVersion;
    private CancellationTokenSource? historyScan;

    private async Task RefreshRecordingsListAsync(string recordingsFolder, bool onlyIfChanged = false,
        string? selectPath = null)
    {
        if (shuttingDownServices || IsDisposed || Disposing) return;
        string root = folderTextBox.Text.Trim();
        int version = ++historyVersion;
        historyScan?.Cancel();
        using var scan = CancellationTokenSource.CreateLinkedTokenSource(backgroundServices.Token);
        historyScan = scan;
        ListViewItem[] items;
        try
        {
            if (historyStamp is null) historyListStatus.Text = "Loading games…";
            var stamp = await Task.Run(() => RecordingCatalog.Stamp(recordingsFolder, false, scan.Token), scan.Token);
            if (IsDisposed || Disposing || version != historyVersion || root != folderTextBox.Text.Trim()) return;
            if (onlyIfChanged && historyStamp == stamp)
            {
                UpdateHistoryActions();
                return;
            }
            _ = RefreshStorageUsageAsync();
            var (games, warnings) = await Task.Run(() => RecordingCatalog.Read(recordingsFolder, root, scan.Token), scan.Token);
            if (IsDisposed || Disposing || version != historyVersion || root != folderTextBox.Text.Trim()) return;
            foreach (var warning in warnings) AppendToLog(warning);
            string? previous = selectPath ?? GetSelectedRecording()?.Name;
            recordingPatches.Clear();
            items = games.OrderByDescending(g => bookmarkedRecordings.Contains(g.GamePath)).ThenByDescending(g => g.Date)
                .Select(CreateRecordingTile).ToArray();
            tabControl1.BufferNextPaint();
            historyScrollView.BeginUpdate();
            try
            {
                historyScrollView.Items.Clear();
                recordingThumbnails.Images.Clear();
                historyScrollView.Items.AddRange(items);
                historyListStatus.Text = items.Length switch
                {
                    0 when string.IsNullOrWhiteSpace(recordingsFolder) => "Choose a folder on Home.",
                    0 => "No active games",
                    1 => "1 active game",
                    _ => $"{items.Length} active games"
                };
                historyStamp = stamp;
            }
            finally { historyScrollView.EndUpdate(); }
            var selected = items.FirstOrDefault(i => string.Equals(i.Name, previous, StringComparison.OrdinalIgnoreCase));
            if (selected != null)
            {
                selected.Selected = true;
                selected.EnsureVisible();
            }
            else if (previous != null)
                historyScrollView_SelectedIndexChanged(historyScrollView, EventArgs.Empty);
            UpdateHistoryActions();
        }
        catch (OperationCanceledException) when (scan.IsCancellationRequested) { return; }
        finally { if (historyScan == scan) historyScan = null; }
        _ = LoadRecordingThumbnailsAsync(items);
    }

    private async Task LoadRecordingThumbnailsAsync(ListViewItem[] items)
    {
        foreach (ListViewItem item in items)
        {
            string gamePath = item.Name;
            if (IsDisposed || Disposing || item.ListView != historyScrollView)
                return;

            try
            {
                uint width = (uint)recordingThumbnails.ImageSize.Width;
                using Image? thumbnail = await Task.Run(() => LoadRecordingThumbnailAsync(gamePath, width));
                // Another refresh may have replaced these rows while awaiting the video preview.
                if (IsDisposed || Disposing || item.ListView != historyScrollView)
                    return;

                if (thumbnail == null)
                    continue;

                // Create the handle before adding images so ImageList copies each bitmap.
                _ = recordingThumbnails.Handle;
                int imageIndex = recordingThumbnails.Images.Count;
                recordingThumbnails.Images.Add(thumbnail);
                item.ImageIndex = imageIndex;
            }
            catch (Exception ex)
            {
                if (IsDisposed || Disposing || item.ListView != historyScrollView)
                    return;

                AppendToLog(
                    $"Could not load thumbnail for {Path.GetFileName(gamePath)}: {ex.Message}"
                );
            }
        }
    }

    private ListViewItem CreateRecordingTile(RecordingSummary game)
    {
        recordingPatches[game.GamePath] = game.Patch;
        string date = (bookmarkedRecordings.Contains(game.GamePath) ? "★ " : "") + game.LocalDate;
        var item = new ListViewItem(new[] { date, game.Duration, game.Match }, -1)
        { Tag = game.Folder, Name = game.GamePath };
        ApplyRecordingPatch(item);
        return item;
    }

    private async Task<Image?> LoadRecordingThumbnailAsync(string gamePath, uint requestedWidth)
    {
        string thumbnailPath = Path.Combine(Path.GetDirectoryName(gamePath)!, "thumbnail.jpg");
        if (File.Exists(thumbnailPath))
        {
            try
            {
                using Image savedThumbnail = Image.FromFile(thumbnailPath);
                return new Bitmap(savedThumbnail);
            }
            catch (Exception ex)
                when (ex
                        is IOException
                            or UnauthorizedAccessException
                            or ArgumentException
                            or OutOfMemoryException
                            or System.Runtime.InteropServices.ExternalException
                )
            {
                AppendToLog($"Could not open {thumbnailPath}: {ex.Message}");
            }
        }

        string videoPath = $"{gamePath}_Video.mp4";
        if (!File.Exists(videoPath))
            return null;

        StorageFile video = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(videoPath));
        using StorageItemThumbnail? preview = await video.GetThumbnailAsync(
            ThumbnailMode.SingleItem,
            requestedWidth
        );
        if (preview == null || preview.Type != ThumbnailType.Image || preview.Size == 0)
            return null;

        using var reader = new DataReader(preview.GetInputStreamAt(0));
        uint size = checked((uint)preview.Size);
        if (await reader.LoadAsync(size) != size)
            return null;

        var bytes = new byte[checked((int)size)];
        reader.ReadBytes(bytes);
        using var stream = new MemoryStream(bytes);
        using Image image = Image.FromStream(stream);
        return new Bitmap(image);
    }

    private ListViewItem? GetSelectedRecording()
    {
        return historyScrollView.SelectedItems.Count > 0
            ? historyScrollView.SelectedItems[0]
            : null;
    }

    private void UpdateHistoryActions()
    {
        var selected = GetSelectedRecording();
        bool hasSelection = selected != null;
        bool saved = selected != null && TranscribeAudio.TranscriptCandidates(selected.Name, GetTranscriptOutputPath(selected.Name)).Any(File.Exists);
        if (reprocessTranscriptMenuItem is not null)
            reprocessTranscriptMenuItem.Enabled = saved && transcribingGamePath is null && !checkingAcceleration
                && !deletingRecording && !editingSpeakerRoles && !shuttingDownServices;
        bool redo = saved && File.Exists(selected!.Name + "_Audio.wav");
        transcribeButton.Text = transcribeButton.AccessibleName =
            selected != null && selected.Name == transcribingGamePath ? "Transcribing…" :
            redo ? "Redo transcription" : saved ? "Reprocess transcript" : "Transcribe";
        historyToolTip.SetToolTip(transcribeButton, redo ? "Transcribe the audio again with the current settings." :
            saved ? "Update the saved transcript and speaker analysis without the original audio." : "Turn recorded voice comms into a transcript.");
        SetPrimaryActionEnabled(
            transcribeButton,
            hasSelection
                && transcribingGamePath == null
                && !checkingAcceleration
                && !deletingRecording
                && !editingSpeakerRoles
        );
        string? replayReason = GetSelectedRecording() is { } replayGame ? ReplayUnavailableReason(replayGame.Name) : "Select a game.";
        openReplayButton.Enabled = hasSelection && replayReason is null && !openingReplay && !deletingRecording && !editingSpeakerRoles;
        openReplayButton.Text = GetSelectedRecording() is { } patchGame && IsRecordingPatchExpired(patchGame.Name) ? "Replay expired" : "Open replay";
        openReplayButton.ForeColor = openReplayButton.Enabled ? AppTheme.Text : AppTheme.Muted;
        openReplayButton.BackColor = openReplayButton.Enabled ? AppTheme.Raised : AppTheme.Inset;
        historyToolTip.SetToolTip(openReplayButton, replayReason ?? "Open this game's saved League replay.");
        openFolderMenuItem.Enabled = hasSelection && !deletingRecording && !editingSpeakerRoles;
        deleteGameMenuItem.Enabled = hasSelection && CanDeleteRecording();
        moreActionsButton.Enabled = hasSelection && !deletingRecording && !editingSpeakerRoles;
        if (editTeamNamesMenuItem is not null)
            editTeamNamesMenuItem.Enabled = hasSelection && !deletingRecording && !copyingGameData;
        UpdateSpeakerRoleEditingAction();
        UpdateAccelerationActions();
        UpdateWorkspaceHistoryActions();
    }

    private bool CanDeleteRecording() =>
        !deletingRecording
        && commsAnalysisCts == null
        && !copyingGameData
        && !editingSpeakerRoles
        && !openingReplay
        && transcribingGamePath == null
        && !startingSession
        && !recordingSession
        && !stoppingSession
        && !savingSession
        && currentSessionData == null;

    private void openFileLocationButton_Click(object? sender, EventArgs e)
    {
        if (deletingRecording || GetSelectedRecording()?.Tag is not string folder)
            return;
        try
        {
            if (!Directory.Exists(folder))
                throw new DirectoryNotFoundException("The recording folder could not be found.");
            var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
            start.ArgumentList.Add(Path.GetFullPath(folder));
            Process.Start(start);
        }
        catch (Exception ex)
            when (ex
                    is IOException
                        or UnauthorizedAccessException
                        or System.ComponentModel.Win32Exception
            )
        {
            MessageBox.Show(
                this,
                ex.Message,
                "Could not open file location",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
        }
    }

    private async void deleteGameButton_Click(object? sender, EventArgs e)
    {
        if (!CanDeleteRecording() || GetSelectedRecording() is not ListViewItem selected)
            return;
        string gamePath = selected.Name;
        int selectedIndex = selected.Index;
        try
        {
            var plan = RecordingHistoryFiles.GetDeletePlan(gamePath);
            DialogResult answer = MessageBox.Show(
                this,
                $"Delete {Path.GetFileName(gamePath).Replace('_', ' ')} and all of its saved files?\n\n"
                    + "This removes its game data, audio, video, saved replay, transcripts, speaker roles, and game-specific analysis.\n\n"
                    + $"Recording folder: {plan.RecordingFolder}\n\nThis cannot be undone.",
                "Delete recording?",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2
            );
            if (answer != DialogResult.Yes || !CanDeleteRecording())
                return;

            deletingRecording = true;
            historyScrollView.Enabled = false;
            UpdateFormControls();
            ++previewRequestId;
            ++commsRequestId;
            DisposeHistoryImages();
            videoReviewWindow?.Close();
            SetReviewMessage("Deleting recording…");
            await Task.Run(() => RecordingHistoryFiles.DeleteGame(gamePath));
            if (IsDisposed || Disposing)
                return;
            AppendToLog($"Deleted recording {Path.GetFileName(gamePath)}.");
            GameStatsCache.Forget(gamePath);
            SetTranscriptionStatus("Recording deleted.", SuccessText);
            await RefreshRecordingsListAsync(plan.RecordingsRoot);
            if (!IsDisposed && !Disposing && historyScrollView.Items.Count > 0)
                historyScrollView
                    .Items[Math.Min(selectedIndex, historyScrollView.Items.Count - 1)]
                    .Selected = true;
            else if (!IsDisposed && !Disposing)
            {
                gameTitleLabel.Text = "Select a recording";
                gameMetadataLabel.Text = "";
                SetReviewMessage("Select a recording to play its video.");
                await RefreshCommsAsync(null);
                RefreshSelectedDraftIcons();
            }
        }
        catch (Exception ex)
            when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (!IsDisposed && !Disposing)
            {
                AppendToLog($"Could not delete {Path.GetFileName(gamePath)}: {ex.Message}");
                MessageBox.Show(
                    this,
                    $"Could not delete all of this game's files.\n\n{ex.Message}",
                    "Could not delete recording",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
                string? recordings = Directory
                    .GetParent(Path.GetDirectoryName(gamePath)!)
                    ?.FullName;
                if (recordings != null)
                    await RefreshRecordingsListAsync(recordings);
            }
        }
        finally
        {
            deletingRecording = false;
            if (!IsDisposed && !Disposing)
            {
                historyScrollView.Enabled = true;
                UpdateFormControls();
            }
        }
    }

    private async void historyScrollView_SelectedIndexChanged(object? sender, EventArgs e)
    {
        videoReview?.Pause();
        int requestId = ++previewRequestId;
        ListViewItem? selected = GetSelectedRecording();
        UpdateHistoryActions();
        SetReviewMessage(selected == null ? "Select a recording to play its video." : "Loading video…");

        gameTitleLabel.Text =
            selected == null
                ? "Select a recording"
                : Path.GetFileName(selected.Name).Replace('_', ' ');
        UpdateSelectedPatch();
        UpdateSelectedTeamNames();

        // Start the media load first so a fast transcript read belongs to the new game.
        Task playback = selected is null || videoReview is null ? Task.CompletedTask : videoReview.LoadRecordingAsync(selected.Name);
        _ = RefreshCommsAsync(selected);
        TrackGameRead(RefreshMatchHistoryAsync(selected?.Name, requestId, playback));
        RefreshSelectedDraftIcons();
        if (selected == null)
            return;

        try
        {
            await playback;
        }
        catch (Exception ex)
        {
            if (requestId == previewRequestId && !IsDisposed && !Disposing)
            {
                SetReviewMessage("Could not open this video.");
                AppendToLog($"Could not open video for {gameTitleLabel.Text}: {ex.Message}");
            }
        }
    }

    private Task RefreshCommsAsync(ListViewItem? selected)
    {
        var pending = LoadCommsAsync(selected);
        TrackGameRead(pending);
        return pending;
    }

    private async Task LoadCommsAsync(ListViewItem? selected)
    {
        int requestId = ++commsRequestId;
        commsLoading?.SetBusy(selected is not null, "Loading comms…");
        ClearCommsShares();
        commsRowStarts.Clear();
        if (selected is not null) videoReview?.SetComms(selected.Name, [], "Loading comms…");
        commsRoleContext = null;
        UpdateSpeakerRoleEditingAction();
        commsGrid.Visible = false;
        commsGrid.Rows.Clear();
        commsStatusLabel.Visible = true;
        commsStatusLabel.ForeColor = MutedText;

        if (selected == null)
        {
            commsStatusLabel.Text = "Select a recording to view its comms.";
            return;
        }

        string gamePath = selected.Name;
        if (string.Equals(transcribingGamePath, gamePath, StringComparison.OrdinalIgnoreCase))
        {
            commsLoading?.SetBusy(true, "Transcribing comms…");
            commsStatusLabel.Text = "Transcribing comms…";
            videoReview?.SetComms(gamePath, [], "Transcribing comms…");
            return;
        }

        commsStatusLabel.Text = "Loading comms…";
        try
        {
            TranscriptionResult? transcript = await ReadTranscriptAsync(gamePath);
            if (requestId != commsRequestId || IsDisposed || Disposing)
                return;

            IReadOnlyDictionary<string, string>? roles = null;
            if (transcript != null && !string.IsNullOrWhiteSpace(transcript.JsonPath))
                roles = await TranscribeAudio.ReadSpeakerRoleLabelsAsync(transcript.JsonPath);
            if (requestId != commsRequestId || IsDisposed || Disposing)
                return;
            if (transcript != null && !string.IsNullOrWhiteSpace(transcript.JsonPath))
                commsRoleContext = new CommsRoleContext(
                    gamePath,
                    transcript,
                    roles ?? new Dictionary<string, string>()
                );
            UpdateSpeakerRoleEditingAction();
            List<(string Time, string Speaker, string Text, string? SpeakerId)> entries =
                BuildCommsEntries(transcript, roles);
            await UpdateVideoCommsAsync(gamePath, transcript, roles, requestId);
            if (requestId != commsRequestId || IsDisposed || Disposing) return;
            commsRowStarts = transcript is null ? new List<double>() :
                TranscriptPostProcessor.GroupForDisplay(transcript.Words ?? []).Select(u => u.Start).ToList();
            if (entries.Count == 0)
            {
                commsStatusLabel.Text =
                    transcript == null
                        ? "No transcript yet. Select Transcribe to generate one."
                        : "No speech was found in this transcript.";
                return;
            }

            var rows = new DataGridViewRow[entries.Count];
            for (int i = 0; i < entries.Count; i++)
            {
                var (time, speaker, text, speakerId) = entries[i];
                rows[i] = new DataGridViewRow();
                rows[i].CreateCells(commsGrid, time, speaker, text);
                rows[i].Tag = speakerId;
                rows[i].Cells[commsTimeColumn.Index].ToolTipText = i < commsRowStarts.Count
                    ? "Click to jump to this comm in the video." : "No timestamp is available for this line.";
                rows[i].Cells[commsSpeakerColumn.Index].ToolTipText =
                    TranscribeAudio.IsEditableSpeaker(speakerId)
                        ? $"{speakerId} · Click to edit speaker roles for this game."
                        : speaker.Contains("overlap", StringComparison.OrdinalIgnoreCase) || speaker.StartsWith("Multiple speakers", StringComparison.Ordinal)
                            ? "Simultaneous speakers detected. Names come from speaker timings; words cannot be attributed to either voice. Use Edit speaker roles to correct either role."
                            : "This speech has no stable speaker ID to edit.";
            }

            commsGrid.Rows.AddRange(rows);
            // Keep paired labels readable in the existing compact role column.
            commsSpeakerColumn.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            commsStatusLabel.Visible = false;
            commsGrid.Visible = true;
            commsGrid.ClearSelection();
            ApplyTranscriptMatch(gamePath);
        }
        catch (Exception ex)
            when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
            )
        {
            if (requestId != commsRequestId || IsDisposed || Disposing)
                return;

            commsStatusLabel.Text = "Could not open this transcript.";
            videoReview?.SetComms(gamePath, [], "Could not open this transcript.");
            commsStatusLabel.ForeColor = ErrorText;
            AppendToLog($"Could not read comms for {Path.GetFileName(gamePath)}: {ex.Message}");
        }
        finally
        {
            if (!IsDisposed && !Disposing && requestId == commsRequestId) commsLoading?.SetBusy(false);
        }
    }

    private static string GetTranscriptOutputPath(string gamePath)
    {
        // Game files live under <root>/Recordings/<game folder>.
        var gameFolder = new DirectoryInfo(Path.GetDirectoryName(gamePath)!);
        return Path.Combine(
            gameFolder.Parent!.Parent!.FullName,
            "Transcriptions",
            gameFolder.Name,
            $"{Path.GetFileName(gamePath)}_transcript.json"
        );
    }

    private static async Task<TranscriptionResult?> ReadTranscriptAsync(string gamePath)
    {
        var transcript = await TranscribeAudio
            .LoadExistingTranscriptAsync(gamePath, GetTranscriptOutputPath(gamePath))
            .ConfigureAwait(false);
        if (transcript == null)
            return null;
        try
        {
            await Task.Run(() => TranscribeAudio.PrepareOverlapDisplay(transcript, gamePath))
                .ConfigureAwait(false);
            try { await TranscribeAudio.EnsureAutomaticSpeakerRolesAsync(transcript).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
            { Debug.WriteLine("Automatic speaker roles: " + ex.Message); }
            return transcript;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static List<(
        string Time,
        string Speaker,
        string Text,
        string? SpeakerId
    )> BuildCommsEntries(
        TranscriptionResult? transcript,
        IReadOnlyDictionary<string, string>? roles = null
    )
    {
        var entries = new List<(string Time, string Speaker, string Text, string? SpeakerId)>();
        if (transcript == null)
            return entries;
        // Display coherent utterances rather than a new row for each uncertain word.
        // Mixed IDs remain explicit; this does not rewrite the diarization or role data.
        foreach (var utterance in TranscriptPostProcessor.GroupForDisplay(transcript.Words ?? []))
        {
            string time =
                $"{Math.Floor(utterance.Start / 60):00}:{Math.Floor(utterance.Start % 60):00}";
            string label;
            if (utterance.OverlappingSpeech)
                label = TranscriptOverlap.Label(utterance.Speakers, roles);
            else if (utterance.Speaker is not null)
                label = TranscribeAudio.FormatSpeakerLabel(utterance.Speaker, roles);
            else
            {
                var alternatives = utterance
                    .Speakers.Select(s => TranscribeAudio.FormatSpeakerLabel(s, roles))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                label =
                    alternatives.Length == 0
                        ? "Unknown"
                        : string.Join(" / ", alternatives) + " (uncertain)";
            }
            entries.Add((time, label, utterance.Text, utterance.Speaker));
        }
        if (entries.Count == 0 && !string.IsNullOrWhiteSpace(transcript.Text))
            foreach (
                var chunk in transcript
                    .Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                    .Chunk(30)
            )
                entries.Add(("—", "Unknown", string.Join(" ", chunk), null));
        return entries;
    }

    private void SetReviewMessage(string message)
    {
        videoReview?.Clear(message);
        previewPlaceholder.Text = message;
        previewPlaceholder.Visible = videoReview is null;
    }

    private (string Key, PictureBox[] Boxes)[] GetDraftIconRows() =>
        new[]
        {
            (
                "allyPicks",
                new[] { b1ChampIcon, b2ChampIcon, b3ChampIcon, b4ChampIcon, b5ChampIcon }
            ),
            (
                "enemyPicks",
                new[] { r1ChampIcon, r2ChampIcon, r3ChampIcon, r4ChampIcon, r5ChampIcon }
            ),
        };

    private void DisposeHistoryImages()
    {
        if (thumbnailPictureBox != null)
        {
            Image? previous = thumbnailPictureBox.Image;
            thumbnailPictureBox.Image = null;
            previous?.Dispose();
        }

        foreach (var (_, boxes) in GetDraftIconRows())
        {
            foreach (PictureBox box in boxes)
            {
                if (box == null)
                    continue;

                Image? previous = box.Image;
                box.Image = null;
                previous?.Dispose();
            }
        }
    }

    private void RefreshSelectedDraftIcons()
    {
        try
        {
            UpdateSelectedDraftIcons();
        }
        catch (Exception ex)
            when (ex
                    is IOException
                        or UnauthorizedAccessException
                        or System.Text.Json.JsonException
                        or ArgumentException
                        or FormatException
                        or InvalidOperationException
                        or KeyNotFoundException
                        or System.Runtime.InteropServices.ExternalException
            )
        {
            AppendToLog($"Could not display draft picks: {ex.Message}");
        }
    }

    private void UpdateSelectedDraftIcons()
    {
        var teams = GetDraftIconRows();

        foreach (var team in teams)
        {
            foreach (PictureBox box in team.Boxes)
            {
                Image? previous = box.Image;
                box.Image = null;
                previous?.Dispose();
                box.AccessibleDescription = null;
                historyToolTip.SetToolTip(box, null);
            }
        }

        if (GetSelectedRecording() is not { } selected || string.IsNullOrWhiteSpace(selected.Name))
            return;
        // Use the same exact game prefix as transcription and recovery. A
        // folder can contain several drafts; its first match may be another game.
        string draftPath = selected.Name + "_DraftData.json";
        if (!File.Exists(draftPath))
        {
            Debug.WriteLine($"No draft JSON found: {draftPath}");
            return;
        }

        string cacheRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "League Data Recorder",
            "DataDragon"
        );

        string? cacheFolder = null;
        Version? latestVersion = null;

        if (Directory.Exists(cacheRoot))
        {
            foreach (string folder in Directory.EnumerateDirectories(cacheRoot))
            {
                if (
                    Version.TryParse(Path.GetFileName(folder), out var version)
                    && (latestVersion == null || version > latestVersion)
                    && File.Exists(Path.Combine(folder, "champion.json"))
                )
                {
                    latestVersion = version;
                    cacheFolder = folder;
                }
            }
        }

        var champions = cacheFolder is null ? new Dictionary<int, ChampionInfo>() :
            LoadChampionCatalog(Path.Combine(cacheFolder, "champion.json"));
        string[] iconFolders = Directory.Exists(cacheRoot)
            ? Directory.EnumerateDirectories(cacheRoot)
                .Select(path => (Path: path, Version: Version.TryParse(Path.GetFileName(path), out var v) ? v : null))
                .Where(entry => entry.Version is not null)
                .OrderByDescending(entry => entry.Version)
                .Select(entry => Path.Combine(entry.Path, "icons")).ToArray()
            : [];

        using var draft = JsonDocument.Parse(File.ReadAllText(draftPath));

        foreach (var team in teams)
        {
            if (
                !draft.RootElement.TryGetProperty(team.Key, out var picks)
                || picks.ValueKind != JsonValueKind.Array
            )
                continue;

            int count = Math.Min(team.Boxes.Length, picks.GetArrayLength());

            for (int i = 0; i < count; i++)
            {
                JsonElement pick = picks[i];

                if (
                    pick.ValueKind != JsonValueKind.Number
                    || !pick.TryGetInt32(out int championId)
                    || championId <= 0
                )
                    continue;
                champions.TryGetValue(championId, out var champion);
                string label = champion?.Name ?? AnalysisChampionDisplayName("Champion " + championId);
                string? iconPath = champion is null ? null : iconFolders
                    .Select(folder => Path.Combine(folder, champion.IconFileName)).FirstOrDefault(File.Exists);
                PictureBox box = team.Boxes[i];
                if (iconPath is not null)
                {
                    using var image = Image.FromFile(iconPath);
                    box.Image = new Bitmap(image);
                }
                else
                {
                    // Recovery succeeded even if the local image cache is
                    // incomplete. Show an identified slot rather than a blank.
                    var placeholder = new Bitmap(64, 64);
                    using var graphics = Graphics.FromImage(placeholder);
                    graphics.Clear(AppTheme.Raised);
                    using var font = new Font(Font.FontFamily, 11, FontStyle.Bold);
                    TextRenderer.DrawText(graphics, champion?.Id is { Length: > 0 } key ? key[..Math.Min(4, key.Length)] : championId.ToString(),
                        font, new Rectangle(0, 0, 64, 64), AppTheme.Text,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    box.Image = placeholder;
                    Debug.WriteLine($"Draft champion {championId} recovered; no cached portrait found.");
                }
                box.AccessibleDescription = label;
                historyToolTip.SetToolTip(box, label + (iconPath is null ? " (portrait unavailable locally)" : ""));
            }
        }
    }

    private async void tabControl1_Selected(object? sender, TabControlEventArgs e)
    {
        if (e.TabPage != historyPageTab)
            return;

        try
        {
            string recordingsFolder = string.IsNullOrWhiteSpace(folderTextBox.Text)
                ? ""
                : GetRecordingDir("Recordings");
            await RefreshRecordingsListAsync(recordingsFolder, onlyIfChanged: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            historyStamp = null;
            historyScrollView.Items.Clear();
            historyListStatus.Text = "Could not load recordings.";
            AppendToLog($"Could not refresh recordings: {ex.Message}");
        }
    }

    private void historyScrollView_ClientSizeChanged(object? sender, EventArgs e)
    {
        int width =
            historyScrollView.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 6;
        Size tileSize = historyScrollView.TileSize;

        if (width > 0 && width != tileSize.Width)
        {
            historyScrollView.TileSize = new Size(width, tileSize.Height);
        }
    }

    private async void transcribeButton_Click(object? sender, EventArgs e) =>
        await RunTranscriptAsync(savedOnly: false);

    private async Task RunTranscriptAsync(bool savedOnly)
    {
        ListViewItem? selected = GetSelectedRecording();
        if (
            deletingRecording
            || editingSpeakerRoles
            || checkingAcceleration
            || transcribingGamePath != null
            || selected?.Tag is not string
        )
            return;

        string gamePath = selected.Name;
        transcribingGamePath = gamePath;
        UpdateHistoryActions();
        string match = Path.GetFileName(gamePath).Replace('_', ' ');

        try
        {
            SetTranscriptionStatus($"{match} · Checking transcript…", MutedText);
            transcriptionProgressBar.Visible = true;
            transcriptionProgressBar.MarqueeAnimationSpeed = 28;
            _ = RefreshCommsAsync(selected);

            IProgress<string> status = new Progress<string>(message =>
            {
                if (transcribingGamePath == gamePath && !IsDisposed && !Disposing)
                {
                    SetTranscriptionStatus($"{match} · {message}", MutedText);
                    AppendToLog($"{match}: {message}");
                }
            });

            string transcriptOutputPath = GetTranscriptOutputPath(gamePath);
            var transcriptionOptions = CreateUiTranscriptionOptions(gamePath) with
            {
                ReprocessSavedOnly = savedOnly,
                ForceRegenerateTranscript = !savedOnly && File.Exists(gamePath + "_Audio.wav") &&
                    TranscribeAudio.TranscriptCandidates(gamePath, transcriptOutputPath).Any(File.Exists)
            };
            SetTranscriptionStatus($"{match} · Checking saved enemy picks…", MutedText);
            await Task.Run(() => RecordedDraftRecovery.TryRecoverAsync(gamePath, status.Report));
            if (IsDisposed || Disposing) return;
            if (string.Equals(GetSelectedRecording()?.Name, gamePath, StringComparison.OrdinalIgnoreCase))
                RefreshSelectedDraftIcons();
            SetTranscriptionStatus($"{match} · Refreshing match timeline…", MutedText);
            await RetryMatchTimelineForProcessingAsync(gamePath);
            if (IsDisposed || Disposing) return;
            // Keep reuse/cleanup/role scoring off the UI thread as well as full transcription.
            RecordingTranscriptionResult result = await Task.Run(() =>
                TranscribeAudio.ProcessRecordingAsync(
                    gamePath,
                    transcriptOutputPath,
                    transcriptionOptions,
                    log: status.Report, cancellationToken: backgroundServices.Token
                )
            );

            if (!IsDisposed && !Disposing)
            {
                if (!result.TranscriptGenerated)
                {
                    ShowReusedTranscriptionDevices();
                }
                else if (result.Transcript.Execution is { } execution)
                {
                    if (result.Transcript.DiarizationExecution is { } diarizationExecution)
                        ShowAccelerationExecution(diarizationExecution);
                    ShowAccelerationExecution(execution);
                }
                else
                {
                    whisperJobLabel.Text = "No speech detected · Whisper did not run";
                    if (result.Transcript.DiarizationExecution is { } diarizationExecution)
                        ShowAccelerationExecution(diarizationExecution);
                    accelerationDetailLabel.Text =
                        "No speech was detected; no Whisper inference was required.";
                }
                string transcriptAction = result.TranscriptGenerated
                    ? "Transcript generated"
                    : "Transcript reused";
                if (result.Transcript.PostProcessing is { } report)
                    transcriptAction += report.SpellMapperStatus switch
                    {
                        "completed" => $" · SpellMapper applied {report.SpellMapperCorrections} edits",
                        "skipped" or "failed" => " · SpellMapper skipped (see log)",
                        _ => ""
                    };
                string rolesAction = result.SpeakerRolesGenerated
                    ? "speaker roles generated"
                    : "existing speaker roles kept";
                if (result.SpeakerRoleError == null)
                    SetTranscriptionStatus(
                        $"{match} · {transcriptAction}, post-processing saved; {rolesAction}.",
                        SuccessText
                    );
                else
                    SetTranscriptionStatus(
                        $"{match} · Post-processing saved. Could not generate speaker roles.",
                        ErrorText
                    );
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
            {
                AppendToLog($"Could not process transcript for {match}: {ex.Message}");
                SetTranscriptionStatus($"{match} · Transcript processing failed.", ErrorText);
                Recovery("Transcript processing failed", ex.Message, "Retry", () =>
                {
                    if (GetSelectedRecording()?.Name == gamePath) _ = RunTranscriptAsync(savedOnly);
                    else tabControl1.SelectedTab = historyPageTab;
                });
            }
        }
        finally
        {
            transcribingGamePath = null;
            if (!IsDisposed && !Disposing)
            {
                transcriptionProgressBar.MarqueeAnimationSpeed = 0;
                transcriptionProgressBar.Visible = false;
                UpdateHistoryActions();
                ListViewItem? current = GetSelectedRecording();
                if (string.Equals(current?.Name, gamePath, StringComparison.OrdinalIgnoreCase))
                    await RefreshCommsAsync(current);
            }
        }
    }

    private void SetTranscriptionStatus(string message, Color color)
    {
        transcriptionStatusLabel.Text = message;
        transcriptionStatusLabel.ForeColor = color;
        historyToolTip.SetToolTip(transcriptionStatusLabel, message);
    }

    private async void openReplayButton_Click(object? sender, EventArgs e)
    {
        if (
            deletingRecording
            || openingReplay
            || GetSelectedRecording()?.Tag is not string selectedPath
        )
        {
            return;
        }

        if (GetSelectedRecording() is { } replaySelection && ReplayUnavailableReason(replaySelection.Name) is not null) return;

        string? gameFolder = Directory.Exists(selectedPath)
            ? selectedPath
            : Path.GetDirectoryName(selectedPath);

        if (gameFolder == null || !Directory.Exists(gameFolder))
        {
            MessageBox.Show(this, "The recording folder could not be found.");
            return;
        }

        // Your folders are named Game_<gameId>_<sessionId>.
        string[] parts = Path.GetFileName(gameFolder).Split('_', 3);
        if (parts.Length < 2 || !long.TryParse(parts[1], out long gameId))
        {
            MessageBox.Show(this, "Could not determine the game ID.");
            return;
        }

        openingReplay = true;
        UpdateHistoryActions();
        try
        {
            string? replayPath = Directory
                .EnumerateFiles(gameFolder, $"*-{gameId}.rofl")
                .FirstOrDefault();

            if (replayPath == null)
            {
                MessageBox.Show(this, "No saved replay was found for this game.");
                return;
            }

            string gamePath = Path.Combine(gameFolder, $"Game_{gameId}");
            if (replayAudio?.TryFocus(gamePath) == true) return;
            var replayOptions = await PrepareReplayAudioAsync(gamePath);
            if (IsDisposed || Disposing) return;
            int[] previousProcesses = ReplayAudioSession.ExistingGameProcesses();
            replayAudio?.Dispose();
            videoReview?.Pause();
            await _leagueClientApi.WatchSavedReplayAsync(gameId, replayPath);
            if (!IsDisposed && !Disposing && replayOptions is not null)
                StartReplayAudio(gamePath, replayOptions, previousProcesses);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open the replay.\n\n{ex.Message}");
        }
        finally
        {
            openingReplay = false;
            if (!IsDisposed && !Disposing)
                UpdateHistoryActions();
        }
    }

    private bool editingSpeakerRoles;

    private sealed record CommsRoleContext(
        string GamePath,
        TranscriptionResult Transcript,
        IReadOnlyDictionary<string, string> Labels
    );

    private CommsRoleContext? commsRoleContext;

    private bool CanEditSpeakerRoles() =>
        !editingSpeakerRoles
        && !deletingRecording
        && !startingSession
        && !stoppingSession
        && !savingSession
        && !allowClose
        && transcribingGamePath == null
        && commsRoleContext is { } view
        && string.Equals(
            GetSelectedRecording()?.Name,
            view.GamePath,
            StringComparison.OrdinalIgnoreCase
        )
        && (
            (view.Transcript.Speakers ?? []).Any(TranscribeAudio.IsEditableSpeaker)
            || (view.Transcript.Words ?? []).Any(w =>
                w is not null && TranscribeAudio.IsEditableSpeaker(w.Speaker)
            )
        );

    private void UpdateSpeakerRoleEditingAction() =>
        editSpeakerRolesButton.Enabled = CanEditSpeakerRoles();

    private async void editSpeakerRolesButton_Click(object? sender, EventArgs e) =>
        await EditSpeakerRolesAsync(null);

    private async void commsGrid_CellClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.ColumnIndex == commsTimeColumn.Index)
        {
            SeekToCommsRow(e.RowIndex);
            return;
        }
        if (
            e.RowIndex >= 0
            && e.ColumnIndex == commsSpeakerColumn.Index
            && commsGrid.Rows[e.RowIndex].Tag is string speaker
            && TranscribeAudio.IsEditableSpeaker(speaker)
        )
            await EditSpeakerRolesAsync(speaker);
    }

    private async void commsGrid_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter && commsGrid.CurrentCell?.ColumnIndex == commsTimeColumn.Index)
        {
            e.Handled = e.SuppressKeyPress = true;
            SeekToCommsRow(commsGrid.CurrentCell.RowIndex);
            return;
        }
        if (
            e.KeyCode == Keys.Enter
            && commsGrid.CurrentCell?.ColumnIndex == commsSpeakerColumn.Index
            && commsGrid.CurrentRow?.Tag is string speaker
            && TranscribeAudio.IsEditableSpeaker(speaker)
        )
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            await EditSpeakerRolesAsync(speaker);
        }
    }

    private void commsGrid_CellMouseEnter(object? sender, DataGridViewCellEventArgs e) =>
        commsGrid.Cursor =
            (e.ColumnIndex == commsTimeColumn.Index && CanSeekToCommsRow(e.RowIndex)) ||
            (
                e.RowIndex >= 0
                && e.ColumnIndex == commsSpeakerColumn.Index
                && CanEditSpeakerRoles()
                && TranscribeAudio.IsEditableSpeaker(commsGrid.Rows[e.RowIndex].Tag as string)
            )
                ? Cursors.Hand
                : Cursors.Default;

    private void commsGrid_CellMouseLeave(object? sender, DataGridViewCellEventArgs e) =>
        commsGrid.Cursor = Cursors.Default;

    private async Task EditSpeakerRolesAsync(string? selectedSpeaker)
    {
        if (!CanEditSpeakerRoles() || commsRoleContext is not { } view)
            return;
        int firstVisibleRow = commsGrid.FirstDisplayedScrollingRowIndex;
        int selectedRow = commsGrid.CurrentCell?.RowIndex ?? -1;
        editingSpeakerRoles = true;
        historyScrollView.Enabled = false;
        commsGrid.Cursor = Cursors.Default;
        UpdateFormControls();
        string gameName = Path.GetFileName(view.GamePath).Replace('_', ' ');
        bool saved = false;
        try
        {
            // Read the current sidecar again rather than editing a potentially stale preview snapshot.
            var labels = await TranscribeAudio.ReadSpeakerRoleLabelsAsync(view.Transcript.JsonPath);
            if (IsDisposed || Disposing)
                return;
            using var dialog = new SpeakerRoleEditorDialog(
                gameName,
                TranscribeAudio.BuildSpeakerRoleEditEntries(view.Transcript, labels),
                selectedSpeaker
            );
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;

            SetTranscriptionStatus($"{gameName} · Saving speaker roles…", MutedText);
            if (dialog.UseAutomaticRoles)
                await Task.Run(() =>
                    TranscribeAudio.AssignSpeakerRolesAsync(view.Transcript.JsonPath)
                );
            else
                await TranscribeAudio.SaveSpeakerRolesAsync(
                    view.Transcript.JsonPath,
                    dialog.Assignments
                );
            saved = true;
            if (!IsDisposed && !Disposing)
            {
                string message = dialog.UseAutomaticRoles
                    ? "Automatic speaker roles restored."
                    : "Manual speaker roles saved for this game.";
                SetTranscriptionStatus($"{gameName} · {message}", SuccessText);
                AppendToLog($"{gameName}: {message}");
            }
        }
        catch (Exception ex)
            when (ex
                    is IOException
                        or InvalidDataException
                        or UnauthorizedAccessException
                        or System.Text.Json.JsonException
                        or ArgumentException
            )
        {
            if (!IsDisposed && !Disposing)
            {
                SetTranscriptionStatus($"{gameName} · Could not save speaker roles.", ErrorText);
                AppendToLog($"Could not save speaker roles for {gameName}: {ex.Message}");
                MessageBox.Show(
                    this,
                    ex.Message,
                    "Speaker roles could not be saved",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
        }
        finally
        {
            editingSpeakerRoles = false;
            if (!IsDisposed && !Disposing)
            {
                historyScrollView.Enabled = true;
                UpdateFormControls();
                if (
                    saved
                    && string.Equals(
                        GetSelectedRecording()?.Name,
                        view.GamePath,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    await RefreshCommsAsync(GetSelectedRecording());
                    if (
                        !IsDisposed
                        && !Disposing
                        && string.Equals(
                            GetSelectedRecording()?.Name,
                            view.GamePath,
                            StringComparison.OrdinalIgnoreCase
                        )
                        && commsGrid.Visible
                        && commsGrid.Rows.Count > 0
                    )
                    {
                        if (firstVisibleRow >= 0)
                            commsGrid.FirstDisplayedScrollingRowIndex = Math.Min(
                                firstVisibleRow,
                                commsGrid.Rows.Count - 1
                            );
                        if (selectedRow >= 0)
                            commsGrid.CurrentCell = commsGrid
                                .Rows[Math.Min(selectedRow, commsGrid.Rows.Count - 1)]
                                .Cells[commsSpeakerColumn.Index];
                    }
                }
            }
        }
    }

}
