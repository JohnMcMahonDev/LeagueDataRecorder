namespace League_Data_Recorder;

internal enum NemoBackend { Auto, Cuda, Vulkan }

internal static class NemoRuntime
{
    internal const string Cpu = "nemo-runtime", Cuda = "nemo-cuda", Vulkan = "nemo-vulkan";

    internal static string Select(TranscriptionDeviceMode mode, NemoBackend backend, bool nvidia, bool vulkan) =>
        mode == TranscriptionDeviceMode.CpuOnly ? Cpu : backend switch
        {
            NemoBackend.Cuda => Cuda,
            NemoBackend.Vulkan => Vulkan,
            _ => nvidia ? Cuda : vulkan ? Vulkan : Cpu
        };

    internal static string Label(string id) => id == Cuda ? "CUDA" : id == Vulkan ? "Vulkan" : "CPU";
    internal static string PathFor(string id) => AssetPaths.Resolve(AssetDownloads.Catalog.Single(a => a.Id == id).Path);
    internal static bool Compatible(string id, NemoCapabilities caps) =>
        caps.GpuExpected && caps.DeviceFlag && (id == Cuda
            ? caps.CudaDeviceAvailable && caps.CudaCompiled == true
            : id == Vulkan && caps.VulkanCompiled == true);

    internal static async Task<TranscriptionExecutionInfo> RunAsync(string audio, string model, string output,
        TranscriptionOptions options, Action<string>? log, CancellationToken token)
    {
        Task<TranscriptionExecutionInfo> Run(TranscriptionOptions selected) =>
            NemoAcceleration.RunDiarizationAsync(audio, model, output, selected, log, token);
        if (!options.DownloadOnDemand) return await Run(options).ConfigureAwait(false);

        string id = options.NemoRuntimeId;
        if (id != Cpu && options.NemoDeviceMode != TranscriptionDeviceMode.CpuOnly)
        {
            try
            {
                await AssetDownloads.RequireAsync([id], log, token).ConfigureAwait(false);
                var gpu = options with { NemoSpeechExecutable = PathFor(id) };
                var caps = await NemoAcceleration.CheckAsync(gpu, cancellationToken: token).ConfigureAwait(false);
                if (!Compatible(id, caps)) throw new InvalidOperationException("No compatible device reported by NeMo.");
                log?.Invoke($"NeMo {Label(id)} · {string.Join(", ", caps.GpuNames)}");
                return await Run(gpu).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException
                or TimeoutException or System.ComponentModel.Win32Exception or UnauthorizedAccessException
                or NotSupportedException or System.Net.Http.HttpRequestException or TaskCanceledException)
            {
                token.ThrowIfCancellationRequested();
                log?.Invoke($"NeMo {Label(id)} failed. Falling back to CPU. {ex.Message}");
                // Only the temporary RTTM for this attempt can be present here.
                if (File.Exists(output)) File.Delete(output);
            }
        }

        await AssetDownloads.RequireAsync([Cpu], log, token).ConfigureAwait(false);
        return await Run(options with { NemoDeviceMode = TranscriptionDeviceMode.CpuOnly,
            NemoSpeechExecutable = PathFor(Cpu) }).ConfigureAwait(false);
    }
}
