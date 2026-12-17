# League Data Recorder

![Platform](https://img.shields.io/badge/platform-Windows%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-9.0-512BD4)
![Language](https://img.shields.io/badge/language-C%23-239120)
![UI](https://img.shields.io/badge/UI-Windows%20Forms-0078D4)

**Record your games. Review your comms. Improve as a team.**

League Data Recorder is a Windows desktop application for capturing and reviewing **League of Legends** matches. Built with competitive players, coaches, and organized teams in mind, it brings match telemetry, champion select, gameplay video, voice communications, and post-game analysis into one workspace.

Instead of reviewing a VOD, a match history page, and team communications separately, use the recorded match to examine what happened in-game alongside what the team was saying at the time.

## Features

### Match recording

- **Automatic capture:** Enable a recording session and let the application detect match transitions and start or stop capture for individual games.
- **Draft data:** Track completed champion picks and bans, with post-game draft reconstruction where available.
- **Game telemetry:** Collect periodic live game snapshots and post-game statistics, including match timeline data when available.
- **Gameplay video:** Capture the League game window as MP4, with configurable video quality and hardware or software encoding.
- **Voice communications:** Capture audio from a selected application together with microphone input.
- **Replay files:** Optionally save League replay files when available, and retain raw game data for further analysis.
- **Spectator recording:** Record from an observer perspective, select the allied side, and configure the voice timing offset.

### VOD and communications review

- Browse recorded games and open saved recordings or League replays.
- Play gameplay video alongside synchronized team communications.
- Navigate timelines for estimated fights, objectives, comms calls, gold, lane matchups, and review flags.
- Display speech captions and jump to relevant calls or fight markers.
- Adjust playback speed, choose visible timeline tracks, and export MP4 clips with recorded comms.
- Bookmark matches for later review.

### Transcription and analysis

- Use **Whisper** for local speech-to-text and word alignment.
- Use **NVIDIA NeMo** for speaker diarization (identifying when different speakers are talking).
- Use **Silero VAD** for voice activity detection and the **audEERING** model for vocal outlook analysis.
- Review recorded games in the analysis workspace and use draft and development workspaces for team preparation and review.
- Configure CPU or supported GPU processing options for speech workloads.
- Share games using the application's game-sharing functionality, backed by Syncthing.

> [!NOTE]
> Transcription, speaker attribution, fight detection, and vocal outlook are automated estimates. Review their results in context rather than treating them as definitive assessments of player intent, emotion, or performance.

## Getting started

### Requirements

| Requirement | Details |
| --- | --- |
| Operating system | 64-bit Windows 10 (version 2004 / build 19041 or newer) or Windows 11 is a suggested baseline; some capture features may require a newer Windows build. |
| Game | League of Legends installed; sign in to the client for player-mode recording. |
| Runtime | .NET 9 Desktop Runtime (x64) for framework-dependent builds. |
| Embedded player | Microsoft Edge WebView2 Runtime. |
| Storage | A writable recording directory with sufficient space for videos, audio, telemetry, and model downloads. |
| Internet | Needed for initial dependency/model downloads, game-related online data, and sharing where applicable. |
| GPU | Optional for supported accelerated processing; CPU options are available for transcription and diarization. |

For development, install the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) or a compatible version of [Visual Studio](https://visualstudio.microsoft.com/) with the **.NET desktop development** workload. Install [WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) if it is not already present.

### Install from a release

If a packaged build is available on the [Releases page](https://github.com/JohnMcMahonDev/LeagueDataRecorder/releases):

1. Download the Windows x64 release archive.
2. Extract the entire archive to a writable folder.
3. Launch `League Data Recorder.exe` from the extracted folder.
4. Follow any prompts to obtain required tools or models.

If no packaged release is available, build the application from source using the steps below.

### Build from source

Open PowerShell on Windows and run:

```powershell
git clone https://github.com/JohnMcMahonDev/LeagueDataRecorder.git
cd LeagueDataRecorder

dotnet restore "League Data Recorder.csproj"
dotnet build "League Data Recorder.csproj" -c Release -p:Platform=x64
dotnet run --project "League Data Recorder.csproj" -c Release -p:Platform=x64
```

Alternatively, open `League Data Recorder.sln` in Visual Studio, select the **x64** platform, restore NuGet packages, and run the project.

### Publish a standalone build

To create a self-contained Windows x64 deployment:

```powershell
dotnet publish "League Data Recorder.csproj" -c Release -r win-x64 --self-contained true -p:Platform=x64 -o publish
```

Run `League Data Recorder.exe` from the resulting `publish` directory. Distribute the complete publish directory rather than the executable alone.

The project excludes bundled models and external tools from published builds by default. The download manifest defines upstream assets for first-use setup. The MSBuild properties `IncludeBundledModels` and `IncludeBundledTools` control optional inclusion; redistributing FFmpeg requires the corresponding licensing and source information expected by the project.

## Usage

### 1. Configure a recording session

1. Launch League of Legends and sign in.
2. Open League Data Recorder and select a recording folder.
3. Set the allied and opposing team names and select the appropriate game type.
4. Choose whether to capture video, voice communications, replay files, and raw match data.
5. Configure the audio source, video settings, and polling interval as needed.

### 2. Record games

1. Select **Start auto-recording** before entering a match. Starting during champion select is also supported, although early draft actions may be missing.
2. Play normally while the application monitors the game lifecycle and captures the enabled data and media.
3. Leave auto-recording enabled between games to collect multiple matches in the same session.
4. After your last game has finished and saved, select **Stop recording** to finalize the session.

For spectator recording, choose the spectator perspective, allied blue/red side, and voice lead offset before starting. The recorder waits for the spectator game window.

### 3. Review a match

1. Open the match history workspace and select a completed recording.
2. Play the recorded video and audio, or select **Open replay** if a compatible replay is available.
3. Select **Transcribe** to process the recorded communications. Model downloads may be needed on first use.
4. Inspect the available timelines, captions, and analysis for the match.
5. Use the **Clip** control in the video player to export a selected segment with recorded voice communications.

### Video player shortcuts

| Key | Action |
| --- | --- |
| `Space` | Play or pause |
| `Left` / `Right` | Seek backward or forward |
| `F` | Fullscreen |
| `T` | Toggle timeline overlays |
| `Esc` | Exit fullscreen |

## Recording storage

The application creates the following directories inside your selected recording folder:

```text
<recording-folder>/
├── Sessions/          # Session metadata and recorded game references
├── Recordings/        # Per-game telemetry, draft data, and saved media
├── Transcriptions/    # Speech processing output
└── Analysis/          # Analysis output
```

Each saved match is organized under `Recordings/Game_<gameId>_<sessionId>/`. Core data files use a `Game_<gameId>` prefix and include:

| File suffix | Contents |
| --- | --- |
| `_DraftData.json` | Recorded or reconstructed champion select data |
| `_ParsedGameData.json` | Processed in-game telemetry |
| `_ParsedPostGameData.json` | Processed match results and post-game statistics |
| `_GameData.json` | Raw game data, when enabled |
| `_PostGameData.json` | Raw post-game data, when enabled |

Depending on capture settings and availability, recordings may also contain MP4 gameplay video, WAV voice audio, replay files, media timing information, and match timeline data. Keep the associated files together when backing up or moving a game.

## Technology stack

| Component | Technology |
| --- | --- |
| Desktop application | C#, .NET 9, Windows Forms |
| Game integration | League Client API and Live Client Data API |
| Video capture | ScreenRecorderLib |
| Audio capture | NAudio and Windows audio capture |
| Embedded review UI | WebView2, HTML, CSS, JavaScript |
| Media processing | FFmpeg / FFprobe |
| Speech recognition | Whisper.net / Whisper large-v3 |
| Speaker diarization | NVIDIA NeMo |
| Voice activity detection | Silero VAD |
| Vocal outlook inference | audEERING, ONNX Runtime / DirectML |
| Game sharing | Syncthing |
| Data serialization | Newtonsoft.Json and System.Text.Json |

External assets are specified in [`download-assets.json`](download-assets.json), including download sources, expected sizes, and checksums. Speech models and optional acceleration runtimes can be large; allow several gigabytes of free space in addition to recording storage.

## Repository structure

```text
LeagueDataRecorder/
├── src/                          # Application logic and supporting modules
├── VideoReview/                  # Embedded web-based video and audio review UI
├── models/emotion/audeering/     # Vocal outlook model assets
├── runtime/nemo/                 # NeMo runtime assets
├── tools/                        # External tool support files
├── resources/                    # Application resources
├── Notices/                      # Third-party notices
├── Properties/                   # Project properties
├── Form1.cs                      # Main form and recording lifecycle
├── Form1.Designer.cs             # Windows Forms layout
├── Form1.resx                    # Form resources
├── Program.cs                    # Application entry point
├── download-assets.json          # External asset download manifest
├── league_aliases.json           # League-specific alias configuration
├── role_word_weights.json        # Role-related vocabulary weights
├── Launch-Diagnostics.cmd        # Startup diagnostic launcher
├── League Data Recorder.csproj    # .NET project configuration
└── League Data Recorder.sln       # Visual Studio solution
```

## Troubleshooting

| Problem | What to try |
| --- | --- |
| Cannot connect to League | Open the League client, sign in, and retry before the match starts. |
| Recording does not start | Check the recording perspective and game state, verify that auto-recording is enabled, and ensure the recording folder is writable. |
| Missing voice audio | Confirm the selected voice application is running, verify microphone access, and review the capture log. |
| Video encoding fails | Try software encoding or lower the video resolution or frame rate. Update graphics drivers if needed. |
| Transcription is slow or fails | Check model downloads and free disk space; try CPU processing if GPU acceleration is unavailable. |
| Video review does not load | Confirm WebView2 is installed and that the saved media files are still present. |
| Replay does not open | Verify that the replay was saved and is compatible with the installed League patch. |
| Application does not launch | Extract the entire package and run `Launch-Diagnostics.cmd` beside the executable, if included. |

The diagnostic launcher writes reports to `%LOCALAPPDATA%\League Data Recorder\Logs` (or a temporary directory when necessary). Include the relevant error message, app version or commit, Windows version, and steps to reproduce when opening an issue. Remove personal information from logs before sharing them.

## Privacy and responsible use

Recorded sessions may contain player identifiers, private team communications, and microphone audio. Obtain permission from participants where required, and review the contents of recordings before sharing or exporting them. When capturing browser-based voice communications, other tabs in the same browser may also be recorded.

Speech processing uses local models, but the application also supports online asset retrieval and game sharing. Do not assume that enabling sharing keeps all recordings exclusively on your device. Keep private team recordings and local settings out of public repositories.

## Contributing

Bug reports, feature suggestions, and code improvements can be submitted through [GitHub Issues](https://github.com/JohnMcMahonDev/LeagueDataRecorder/issues) and [Pull Requests](https://github.com/JohnMcMahonDev/LeagueDataRecorder/pulls).

For code changes, build the x64 configuration, test the affected workflow on Windows, and describe the change and testing performed in the pull request. Avoid committing generated recordings, downloaded models, credentials, or personal configuration files.

## Third-party dependencies and licensing

This project integrates several separately licensed libraries, models, and tools. Consult the [Notices directory](Notices), upstream license terms, and the asset manifest before redistributing the application or bundled dependencies. In particular, the manifest identifies the audEERING outlook model as non-commercial.

No project-wide license file is visible in the repository root. Do not assume that the application's source code is licensed for reuse or redistribution without permission from the copyright holder.

## Disclaimer

League Data Recorder is an independent project and is not an official Riot Games product. League of Legends and associated game assets belong to their respective owners. Use the application in accordance with applicable Riot Games policies, third-party license terms, and recording/privacy requirements.

---

Developed by [JohnMcMahonDev](https://github.com/JohnMcMahonDev).
