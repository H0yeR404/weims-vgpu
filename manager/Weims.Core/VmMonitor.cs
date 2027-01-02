// SPDX-License-Identifier: GPL-2.0-or-later
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace Weims.Core;

/// <summary>
/// One reading of a running VM, as the host sees it. A value is null where it cannot be known yet (the first
/// reading has nothing to compare with) or at all (no GPU counters, a runtime that does not count frames).
/// </summary>
/// <param name="Cpu">QEMU's processor time, in percent of the VM's processors.</param>
/// <param name="Gpu">QEMU's use of its busiest GPU engine, in percent, as Task Manager shows it.</param>
/// <param name="MemoryBytes">QEMU's working set: the guest's memory it has touched, and QEMU's own.</param>
/// <param name="MemoryLimitBytes">The memory the VM is configured with.</param>
/// <param name="FramesPerSecond">The frames the VM's display windows presented, a second.</param>
public sealed record VmReading(double? Cpu, double? Gpu, long? MemoryBytes, long MemoryLimitBytes, double? FramesPerSecond)
{
    public string? Diagnostics { get; init; }
    public int? ActiveProcessors { get; init; }
}

/// <summary>
/// Reads how much of the host a running VM uses: its QEMU process's processor time and memory from Windows,
/// its GPU engines from Windows's GPU counters (the ones Task Manager shows), and the frames its windows
/// presented from QEMU's display device, where the runtime counts them (EngineSettings.SupportsFrameCount).
/// Nothing reaches the guest. One instance follows one VM; a VM that starts again is followed from its new process.
/// </summary>
public sealed class VmMonitor : IDisposable
{
    readonly VmConfig config;
    readonly EngineSettings engine;
    Process? process;
    (DateTime At, TimeSpan Cpu)? lastCpu;
    (DateTime At, ulong Frames)? lastFrames;
    GpuCounters? gpu;
    bool gpuFailed, requestedProcessors;
    DateTime nextDiagnostics;
    int? activeProcessors;
    string? diagnostics;

    public VmMonitor(VmConfig config, EngineSettings engine) { this.config = config; this.engine = engine; }
    public VmConfig Config => config;

    /// <summary>A reading of the VM now; null where it does not run. Waits for QMP for up to two seconds.</summary>
    public async Task<VmReading?> Read(CancellationToken token)
    {
        var rt = VmService.Runtime(config);
        if (rt == null || !VmService.ProcessMatches(rt)) { Forget(); return null; }
        int pid = rt["pid"]!.GetValue<int>();
        if (process == null || process.Id != pid)
        {
            Forget();
            try { process = Process.GetProcessById(pid); } catch (ArgumentException) { return null; }
        }
        process.Refresh();
        if (process.HasExited) { Forget(); return null; }
        var now = DateTime.UtcNow;
        var cpuTime = process.TotalProcessorTime;
        double? cpu = lastCpu is { } before ? CpuPercent(cpuTime - before.Cpu, now - before.At, activeProcessors ?? config.Cpus) : null;
        lastCpu = (now, cpuTime);
        long memory = process.WorkingSet64;
        double? gpuPercent = null;
        if (!gpuFailed)
        {
            try { gpu ??= new GpuCounters(); gpuPercent = GpuPercent(gpu.Read(), pid); }
            catch (Exception e) when (e is Win32Exception or DllNotFoundException or EntryPointNotFoundException) { gpuFailed = true; gpu?.Dispose(); gpu = null; }
        }
        double? fps = null;
        if (engine.SupportsFrameCount)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                using var qmp = await VmService.OpenQmp(config, timeout.Token);
                var frames = (await qmp.Execute("qom-get", FrameCount(), timeout.Token))?.GetValue<ulong>();
                var at = DateTime.UtcNow;
                if (frames is { } count)
                {
                    if (lastFrames is { } seen) fps = Rate(seen.Frames, count, at - seen.At);
                    lastFrames = (at, count);
                }
                // Rootstock may run fewer processors than the saved configuration.
                // Reuse the frame connection and query once per QEMU process.
                if (config.IsArm64 && !requestedProcessors)
                {
                    requestedProcessors = true;
                    activeProcessors = await ProcessorCount(qmp, timeout.Token);
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or TimeoutException or InvalidOperationException or FormatException) { lastFrames = null; }
        }
        if (now >= nextDiagnostics)
        {
            var directory = rt["run_directory"]?.GetValue<string>() ?? Path.Combine(config.DirectoryPath, "logs");
            diagnostics = VmDiagnostics.Recent(directory, config.IsArm64);
            nextDiagnostics = now.AddSeconds(5);
        }
        return new(cpu, gpuPercent, memory, (long)config.MemoryMiB * 1024 * 1024, fps) { Diagnostics = diagnostics, ActiveProcessors = activeProcessors };
    }

    /// <summary>The QMP arguments that read the frames QEMU's display device (LaunchPlan's gfx) has presented.</summary>
    public static JsonObject FrameCount() => new() { ["path"] = "/machine/peripheral/gfx", ["property"] = "x-frames" };

    public static async Task<int?> ProcessorCount(QmpClient qmp, CancellationToken token) =>
        await qmp.Execute("query-cpus-fast", token) is JsonArray { Count: > 0 } processors ? processors.Count : null;

    /// <summary>Processor time <paramref name="used"/> over <paramref name="elapsed"/>, in percent of <paramref name="processors"/> processors; null for no time.</summary>
    public static double? CpuPercent(TimeSpan used, TimeSpan elapsed, int processors)
    {
        if (elapsed <= TimeSpan.Zero || processors <= 0) return null;
        return Math.Clamp(used.TotalSeconds / elapsed.TotalSeconds / processors * 100, 0, 100);
    }

    /// <summary>
    /// What Task Manager shows as a process's GPU: of each engine (one GPU's 3D, copy, video and so on), the
    /// process's use summed over the counter's instances, and the busiest engine of all. Null where Windows
    /// counts no engine for the process. Instances are named
    /// <c>pid_1234_luid_0x00000000_0x0000D1F4_phys_0_eng_0_engtype_3D</c>.
    /// </summary>
    public static double? GpuPercent(IEnumerable<(string Instance, double Value)> engines, int pid)
    {
        string prefix = "pid_" + pid.ToString(CultureInfo.InvariantCulture) + "_";
        var mine = engines.Where(e => e.Instance.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        if (mine.Count == 0) return null;
        return Math.Clamp(mine.GroupBy(e => Engine(e.Instance), StringComparer.OrdinalIgnoreCase).Max(g => g.Sum(e => e.Value)), 0, 100);
        // The GPU (its luid) and the engine's type: what is left of the name after the process and the engine's number.
        static string Engine(string instance)
        {
            int luid = instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase), phys = instance.IndexOf("_phys_", StringComparison.OrdinalIgnoreCase), type = instance.IndexOf("engtype_", StringComparison.OrdinalIgnoreCase);
            if (luid < 0 || phys < luid || type < 0) return instance;
            return instance[luid..phys] + "|" + instance[type..];
        }
    }

    /// <summary>Frames a second between two readings of the counter; null where it went back (QEMU started again).</summary>
    public static double? Rate(ulong before, ulong now, TimeSpan elapsed)
    {
        if (now < before || elapsed <= TimeSpan.Zero) return null;
        return (now - before) / elapsed.TotalSeconds;
    }

    void Forget()
    {
        process?.Dispose(); process = null; lastCpu = null; lastFrames = null;
        nextDiagnostics = default; diagnostics = null; activeProcessors = null; requestedProcessors = false;
    }

    public void Dispose() { Forget(); gpu?.Dispose(); gpu = null; }

    /// <summary>
    /// Windows's "GPU Engine" counters through PDH, all processes at once: the set has one instance per process and
    /// engine, and PDH collects a wildcard's instances again at each reading, so a process that starts later is seen.
    /// A rate counter: the first reading after opening has no value.
    /// </summary>
    sealed class GpuCounters : IDisposable
    {
        IntPtr query, counter;
        public GpuCounters()
        {
            Check(PdhOpenQuery(null, IntPtr.Zero, out query));
            try { Check(PdhAddEnglishCounter(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out counter)); Check(PdhCollectQueryData(query)); }
            catch { PdhCloseQuery(query); query = IntPtr.Zero; throw; }
        }
        public List<(string Instance, double Value)> Read()
        {
            var list = new List<(string, double)>();
            if (PdhCollectQueryData(query) != 0) return list;
            uint size = 0, count = 0;
            uint status = PdhGetFormattedCounterArray(counter, FormatDouble, ref size, ref count, IntPtr.Zero);
            if (status != MoreData || size == 0) return list;
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArray(counter, FormatDouble, ref size, ref count, buffer) != 0) return list;
                int stride = Marshal.SizeOf<Item>();
                for (int i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<Item>(buffer + i * stride);
                    if (item.Status is 0 or 1 && Marshal.PtrToStringUni(item.Name) is { } name) list.Add((name, item.Value));
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
            return list;
        }
        public void Dispose() { if (query != IntPtr.Zero) { PdhCloseQuery(query); query = IntPtr.Zero; } }
        static void Check(uint status) { if (status != 0) throw new Win32Exception((int)status); }
        const uint FormatDouble = 0x00000200 | 0x00008000; // PDH_FMT_DOUBLE | PDH_FMT_NOCAP100
        const uint MoreData = 0x800007D2; // PDH_MORE_DATA
        [StructLayout(LayoutKind.Sequential)] struct Item { public IntPtr Name; public uint Status; public double Value; }
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, ref uint count, IntPtr items);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
    }
}
