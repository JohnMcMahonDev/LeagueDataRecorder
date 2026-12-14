using ScreenRecorderLib;
using System.Diagnostics;

namespace League_Data_Recorder
{
    internal class RecordApplicationVideo
    {
        private Recorder? recorder;

        private TaskCompletionSource<
            (string? FilePath, string? Error)>? completion;

        private readonly SemaphoreSlim stopLock = new(1, 1);
        private readonly object stopTaskLock = new();
        private string? capturePath;

        public Task<(string? FilePath, string? Error)>? Completion
            => completion?.Task;

        private Task<(string? FilePath, string? Error)>? pendingStop;

        private bool stopTimedOut;
        private bool preserveLateCapture;

        private readonly object videoTimingLock = new();
        public VideoRenderingSettings RenderingSettings { get; set; } = new();
        public string? NativeLogPath { get; private set; }
        public string CaptureDescription { get; private set; } = "League window";
        internal static string DiagnosticLogDirectory => PreferenceFiles.PathFor("Logs");
        private double? firstFrameReadyClockSeconds;
        private double? fileStartClockSeconds;
        private double? previousFrameClockSeconds;

        // Hardware encoding reduces CPU contention with the game.
        public bool UseHardwareEncoding { get; set; } = true;
        public double? FirstFrameReadyClockSeconds { get; private set; }
        public double? FirstFrameEndSeconds { get; private set; }
        public double? DurationSeconds { get; private set; }
        public int FrameCount { get; private set; }
        public int LastNativeFrameNumber { get; private set; }
        public int? FirstRecordedFrameNumber { get; private set; }
        public int? EncodedSampleCount { get; private set; }
        public double MaximumFrameCallbackGapSeconds { get; private set; }
        public string? TimingError { get; private set; }
        public string TimingSource => "First Recording status before encoding minus first MP4 presentation end; verified against delivered frame callbacks";

        public double? FileStartClockSeconds
        {
            get
            {
                lock (videoTimingLock)
                {
                    return fileStartClockSeconds;
                }
            }
        }

        public void StartVideoRecording(
            IntPtr gameWindow, string outputPath)
        {
            if (gameWindow == IntPtr.Zero)
                throw new ArgumentException(
                    "A valid game window is required.",
                    nameof(gameWindow));

            ReleaseCompletedStopBeforeStart();

            if (recorder != null)
                throw new InvalidOperationException(
                    "Video recording is already active or stopping.");

            var settings = RenderingSettings.Validate();
            NativeLogPath = null;
            var (source, description) = CreateCaptureSource(gameWindow, settings);
            CaptureDescription = description;
            if (settings.EnableDiagnostics)
            {
                try
                {
                    Directory.CreateDirectory(DiagnosticLogDirectory);
                    NativeLogPath = Path.Combine(DiagnosticLogDirectory,
                        $"video-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{Guid.NewGuid():N}.log");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { AppDiagnostics.Record("Detailed video logging unavailable: " + ex.Message); }
            }
            var options = new RecorderOptions
            {
                SourceOptions = new SourceOptions
                {
                    RecordingSources =
                    {
                        source
                    }
                },

                VideoEncoderOptions = new VideoEncoderOptions
                {
                    Framerate = settings.Framerate,
                    IsFixedFramerate = settings.FixedFramerate,
                    Bitrate = settings.Bitrate,
                    Quality = settings.Quality,
                    Encoder = new H264VideoEncoder
                    {
                        EncoderProfile = settings.Profile switch
                        {
                            VideoH264Profile.High => H264Profile.High,
                            VideoH264Profile.Baseline => H264Profile.Baseline,
                            _ => H264Profile.Main
                        },
                        BitrateMode = settings.RateControl switch
                        {
                            VideoRateControl.VariableBitrate => H264BitrateControlMode.UnconstrainedVBR,
                            VideoRateControl.Quality => H264BitrateControlMode.Quality,
                            _ => H264BitrateControlMode.CBR
                        }
                    },
                    IsHardwareEncodingEnabled = UseHardwareEncoding,
                    IsLowLatencyEnabled = settings.LowLatency,
                    IsThrottlingDisabled = false,
                    IsMp4FastStartEnabled = true,
                    IsFragmentedMp4Enabled = false
                },

                OutputOptions = new OutputOptions
                {
                    RecorderMode = RecorderMode.Video,
                    OutputFrameSize = new ScreenSize(settings.Width, settings.Height),
                    Stretch = StretchMode.Uniform,
                    IsVideoFramePreviewEnabled = false
                },

                LogOptions = new LogOptions
                {
                    IsLogEnabled = NativeLogPath is not null,
                    LogFilePath = NativeLogPath ?? string.Empty,
                    LogSeverityLevel = ScreenRecorderLib.LogLevel.Debug
                },

                MouseOptions = new MouseOptions
                {
                    IsMousePointerEnabled = settings.CaptureCursor,
                    IsMouseClicksDetected = false
                },

                AudioOptions = new AudioOptions
                {
                    IsAudioEnabled = false
                }
            };

            var finished = new TaskCompletionSource<
                (string? FilePath, string? Error)>(
                    TaskCreationOptions.RunContinuationsAsynchronously);

            lock (videoTimingLock)
            {
                firstFrameReadyClockSeconds = null;
                fileStartClockSeconds = null;
                previousFrameClockSeconds = null;
                FirstFrameReadyClockSeconds = null;
                FirstFrameEndSeconds = null;
                DurationSeconds = null;
                FrameCount = 0;
                LastNativeFrameNumber = 0;
                FirstRecordedFrameNumber = null;
                EncodedSampleCount = null;
                MaximumFrameCallbackGapSeconds = 0;
                TimingError = null;
            }
            Recorder newRecorder = Recorder.CreateRecorder(options);

            newRecorder.OnStatusChanged += (_, e) =>
            {
                // The first Recording notification anchors the end of the first MP4 sample.
                if (e.Status != RecorderStatus.Recording) return;
                double now = MediaClock.NowSeconds;
                lock (videoTimingLock) firstFrameReadyClockSeconds ??= now;
            };

            newRecorder.OnFrameRecorded += (_, e) =>
            {
                // Frame callbacks measure capture health; MP4 timing comes from the file.
                double now = MediaClock.NowSeconds;
                lock (videoTimingLock)
                {
                    FrameCount++;
                    FirstRecordedFrameNumber ??= e.FrameNumber;
                    LastNativeFrameNumber = Math.Max(LastNativeFrameNumber, e.FrameNumber);
                    if (previousFrameClockSeconds is double previous)
                        MaximumFrameCallbackGapSeconds = Math.Max(MaximumFrameCallbackGapSeconds, now - previous);
                    previousFrameClockSeconds = now;
                }
            };

            newRecorder.OnRecordingComplete += (_, e) =>
                finished.TrySetResult((e.FilePath, null));

            newRecorder.OnRecordingFailed += (_, e) =>
            {
                lock (stopTaskLock)
                {
                    if (!ReferenceEquals(recorder, newRecorder) ||
                        !finished.TrySetResult((null, e.Error))) return;
                    lock (videoTimingLock) TimingError = e.Error;
                    // Native teardown may wait for this callback to return.
                    // Atomically publish failure and queue disposal off-thread;
                    // Stop must share this worker even if it finishes immediately.
                    BeginStop(newRecorder, finished);
                }
            };

            recorder = newRecorder;
            completion = finished;
            capturePath = outputPath;

            try
            {
                newRecorder.Record(outputPath);
            }
            catch (Exception ex)
            {
                finished.TrySetResult((null, ex.Message));
                lock (videoTimingLock) TimingError = ex.Message;
                BeginStop(newRecorder, finished);
                throw;
            }
        }

        private static (RecordingSourceBase Source, string Description) CreateCaptureSource(
            IntPtr gameWindow, VideoRenderingSettings settings)
        {
            if (settings.CaptureMethod == VideoCaptureMethod.Window)
                return (new WindowRecordingSource(gameWindow)
                {
                    IsBorderRequired = false,
                    IsCursorCaptureEnabled = settings.CaptureCursor
                }, "League window (Windows capture)");

            // Resolve the monitor at capture start so moving League between
            // monitors before a game does not select the wrong display.
            string deviceName = Screen.FromHandle(gameWindow).DeviceName;
            bool duplication = settings.CaptureMethod == VideoCaptureMethod.MonitorDesktopDuplication;
            return (new DisplayRecordingSource(deviceName)
            {
                RecorderApi = duplication ? RecorderApi.DesktopDuplication : RecorderApi.WindowsGraphicsCapture,
                IsBorderRequired = false,
                IsCursorCaptureEnabled = settings.CaptureCursor
            }, $"League monitor {deviceName} ({(duplication ? "desktop duplication" : "Windows capture")})");
        }

        private Task<(string? FilePath, string? Error)> BeginStop(Recorder activeRecorder,
            TaskCompletionSource<(string? FilePath, string? Error)> finished)
        {
            lock (stopTaskLock)
            {
                // A late failure callback must not dispose a retired recorder
                // again or attach its cleanup task to the next capture.
                if (!ReferenceEquals(recorder, activeRecorder)) return finished.Task;
                return pendingStop ??= Task.Run(async () =>
                {
                    (string? FilePath, string? Error) result;
                    try
                    {
                        if (!finished.Task.IsCompleted) activeRecorder.Stop();
                        result = await finished.Task.ConfigureAwait(false);
                    }
                    catch (Exception ex) { result = (null, ex.Message); }
                    try { activeRecorder.Dispose(); }
                    catch (Exception ex)
                    {
                        result = (null, result.Error is null ? ex.Message
                            : result.Error + " Recorder cleanup: " + ex.Message);
                    }
                    return result;
                });
            }
        }

        public async Task<string?> StopVideoRecordingAsync(bool keepOnTimeout = false)
        {
            await stopLock.WaitAsync();

            try
            {
                Recorder? activeRecorder = recorder;
                var finished = completion;

                if (activeRecorder == null || finished == null)
                    return null;

                var stopTask = BeginStop(activeRecorder, finished);

                (string? FilePath, string? Error) result;

                try
                {
                    result = await stopTask.WaitAsync(
                        TimeSpan.FromSeconds(20));
                }
                catch (TimeoutException ex)
                {
                    stopTimedOut = true;
                    preserveLateCapture |= keepOnTimeout;
                    TimingError = "Video finalization timed out; the recorder is still stopping.";

                    throw new TimeoutException(
                        "Video finalization timed out. " +
                        "The recorder is still stopping.", ex);
                }
                catch
                {
                    // A faulted worker has finished. Don't keep stale references.
                    ClearRecorderState();
                    throw;
                }

                // The worker finished, including disposal.
                bool discardResult = stopTimedOut;
                bool preserve = preserveLateCapture;

                ClearRecorderState();

                if (result.Error != null)
                {
                    TimingError = result.Error;
                    throw new InvalidOperationException(result.Error);
                }

                if (discardResult)
                {
                    // A late result must not be assigned to a later game.
                    if (!preserve)
                        RecordingFileCleanup.TryDelete(result.FilePath, message => Debug.WriteLine(message));

                    return null;
                }

                // Successful encoding and timing inspection are separate steps.
                // Return the completed file so the caller can save it BEFORE
                // reading optional timing metadata.
                return result.FilePath;
            }
            finally
            {
                stopLock.Release();
            }
        }

        internal async Task ReadSavedVideoTimingAsync(string videoPath)
        {
            try
            {
                Mp4VideoTimeline timeline = await Task.Run(() => Mp4VideoTimeline.Read(videoPath));
                lock (videoTimingLock)
                {
                    DurationSeconds = timeline.DurationSeconds;
                    EncodedSampleCount = timeline.SampleCount;
                    if (firstFrameReadyClockSeconds is not double first)
                        throw new InvalidDataException("The recorder did not supply its first-frame status event.");
                    // Retain this header value for diagnostics even if frame-count
                    // verification rejects automatic audio alignment.
                    FirstFrameEndSeconds = timeline.FirstFrameEndSeconds;
                    if (FirstRecordedFrameNumber != 1 || timeline.SampleCount != FrameCount)
                        throw new InvalidDataException($"Video timing cannot be verified: {FrameCount} captured frames, {timeline.SampleCount} MP4 samples.");
                    fileStartClockSeconds = first - timeline.FirstFrameEndSeconds;
                    TimingError = null;
                }
            }
            catch (Exception ex)
            {
                // InvalidDataException is not an IOException. Treat all inspection
                // failures as unavailable timing, never as a failed video save.
                // The MP4 has already been saved; leave the original WAV unchanged.
                lock (videoTimingLock)
                {
                    fileStartClockSeconds = null;
                    TimingError = ex.Message;
                }
            }
            finally
            {
                lock (videoTimingLock) FirstFrameReadyClockSeconds = firstFrameReadyClockSeconds;
            }
        }

        private void ClearRecorderState()
        {
            lock (stopTaskLock)
            {
                recorder = null;
                completion = null;
                pendingStop = null;
                capturePath = null;
                stopTimedOut = false;
                preserveLateCapture = false;
            }
        }

        private void ReleaseCompletedStopBeforeStart()
        {
            var finishedStop = pendingStop;

            if (finishedStop == null || !finishedStop.IsCompleted)
                return;

            try
            {
                var result = finishedStop.GetAwaiter().GetResult();
                // A previous failed/timed-out capture must not poison the next
                // game. Its unique temporary file is never reused.
                if (!preserveLateCapture)
                    RecordingFileCleanup.TryDelete(result.FilePath ?? capturePath, message => Debug.WriteLine(message));
            }
            finally
            {
                // The worker has finished, including its disposal attempt.
                ClearRecorderState();
            }
        }
    }
}
