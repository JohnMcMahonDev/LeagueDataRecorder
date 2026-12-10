using Microsoft.ML.OnnxRuntime;

namespace League_Data_Recorder;

public enum EmotionDeviceMode
{
    Auto,
    CpuOnly,
}

internal static class CommsEmotionAcceleration
{
    // A failed GPU attempt is disposed by infer before the CPU retry. Recompute all
    // windows so a completed report never mixes estimates from two backends.
    internal static T WithCpuFallback<T>(EmotionInferenceOptions options, Func<bool, T> infer,
        Action<string>? log, CancellationToken token, out string provider)
    {
        token.ThrowIfCancellationRequested();
        if (options.DeviceMode == EmotionDeviceMode.Auto)
        {
            try
            {
                log?.Invoke($"Loading audEERING emotion model (DirectML GPU adapter {options.GpuDevice})…");
                T result = infer(true);
                token.ThrowIfCancellationRequested();
                provider = "DirectML (CPU fallback allowed for unsupported operations)";
                return result;
            }
            catch (Exception ex) when (ex is OnnxRuntimeException or DllNotFoundException
                or EntryPointNotFoundException or BadImageFormatException or TypeInitializationException
                or NotSupportedException)
            {
                token.ThrowIfCancellationRequested();
                log?.Invoke("Outlook GPU attempt failed; restarting outlook inference on CPU: " + ex.GetBaseException().Message);
            }
        }
        token.ThrowIfCancellationRequested();
        log?.Invoke("Loading audEERING emotion model (ONNX Runtime, CPU)…");
        T cpuResult = infer(false);
        token.ThrowIfCancellationRequested();
        provider = "CPU";
        return cpuResult;
    }

    internal static SessionOptions CreateSessionOptions(EmotionInferenceOptions options, bool useGpu)
    {
        if (useGpu && !OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("DirectML requires Windows and a DirectX 12 GPU.");
        var sessionOptions = new SessionOptions();
        try
        {
            sessionOptions.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
            sessionOptions.IntraOpNumThreads = options.CpuThreads > 0
                ? options.CpuThreads : Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
            sessionOptions.InterOpNumThreads = 1;
            sessionOptions.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL;
            if (useGpu)
            {
                // DirectML requires sequential execution and disabled memory patterns.
                sessionOptions.EnableMemoryPattern = false;
                sessionOptions.AppendExecutionProvider_DML(options.GpuDevice);
            }
            return sessionOptions;
        }
        catch
        {
            sessionOptions.Dispose();
            throw;
        }
    }
}
