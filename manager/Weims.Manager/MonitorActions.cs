// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Weims.Core;

namespace Weims.Manager;

/// <summary>
/// The overview's four tiles: processor, GPU, memory and frame rate of the running VM, each a figure, its unit and a
/// level from 0 to 100 for its bar. A dash where a figure is not known; the note under the tiles says why.
/// </summary>
public sealed class LiveFigures : Observable
{
    string cpu = "—", cpuUnit = "", gpu = "—", gpuUnit = "", memory = "—", memoryUnit = "", frames = "—", framesUnit = "", note = "";
    double cpuLevel, gpuLevel, memoryLevel, framesLevel;
    public string Cpu { get => cpu; private set => Set(ref cpu, value); }
    public string CpuUnit { get => cpuUnit; private set => Set(ref cpuUnit, value); }
    public double CpuLevel { get => cpuLevel; private set => Set(ref cpuLevel, value); }
    public string Gpu { get => gpu; private set => Set(ref gpu, value); }
    public string GpuUnit { get => gpuUnit; private set => Set(ref gpuUnit, value); }
    public double GpuLevel { get => gpuLevel; private set => Set(ref gpuLevel, value); }
    public string Memory { get => memory; private set => Set(ref memory, value); }
    public string MemoryUnit { get => memoryUnit; private set => Set(ref memoryUnit, value); }
    public double MemoryLevel { get => memoryLevel; private set => Set(ref memoryLevel, value); }
    public string Frames { get => frames; private set => Set(ref frames, value); }
    public string FramesUnit { get => framesUnit; private set => Set(ref framesUnit, value); }
    public double FramesLevel { get => framesLevel; private set => Set(ref framesLevel, value); }
    string? diagnostics, processorNote;
    public string? ProcessorNote { get => processorNote; private set => Set(ref processorNote, value); }
    public string? Diagnostics { get => diagnostics; private set => Set(ref diagnostics, value); }
    public string Note { get => note; private set => Set(ref note, value); }

    VmReading? last;
    bool counted;
    public void RefreshLanguage() => Show(last, counted);

    const double GiB = 1024.0 * 1024 * 1024;
    /// <summary>The frame rate a full bar stands for: the 60 Hz most displays refresh at.</summary>
    const double FullFrames = 60;

    /// <summary>Shows a reading; null for a VM that does not run. <paramref name="framesCounted"/>: the runtime counts frames.</summary>
    public void Show(VmReading? reading, bool framesCounted)
    {
        last = reading;
        Diagnostics = string.IsNullOrEmpty(reading?.Diagnostics) ? null : reading.Diagnostics;
        ProcessorNote = reading?.ActiveProcessors is int n
            ? Text.Get($"实际使用 {n} 个虚拟核心", $"{n} active vCPUs", $"使用中の vCPU は {n} 個です") : null;
        counted = framesCounted;
        var invariant = CultureInfo.InvariantCulture;
        (Cpu, CpuUnit, CpuLevel) = Percent(reading?.Cpu);
        (Gpu, GpuUnit, GpuLevel) = Percent(reading?.Gpu);
        if (reading?.MemoryBytes is long bytes)
        {
            Memory = (bytes / GiB).ToString("0.0", invariant);
            MemoryUnit = " / " + (reading.MemoryLimitBytes / GiB).ToString("0.#", invariant) + " GiB";
            MemoryLevel = reading.MemoryLimitBytes > 0 ? Math.Clamp(bytes * 100.0 / reading.MemoryLimitBytes, 0, 100) : 0;
        }
        else { Memory = "—"; MemoryUnit = ""; MemoryLevel = 0; }
        if (reading?.FramesPerSecond is double fps) { Frames = Math.Round(fps).ToString(invariant); FramesUnit = " FPS"; FramesLevel = Math.Clamp(fps / FullFrames * 100, 0, 100); }
        else { Frames = "—"; FramesUnit = ""; FramesLevel = 0; }
        Note = reading == null
            ? Text.Get("虚拟机运行时，这里每秒显示一次它占用的资源。", "While the VM runs, what it takes of this PC shows here, once a second.", "VM の実行中は、この PC のリソースの使用状況がここに毎秒表示されます。")
            : !framesCounted
            ? Text.Get("当前运行组件不报告帧率，更新运行组件后才有。", "This runtime does not report the frame rate; it comes with a runtime update.", "このランタイムはフレームレートを報告しません。ランタイムをアップデートすると表示されます。")
            : Text.Get("CPU 按虚拟机的处理器核心数计；GPU 是 QEMU 最忙的 GPU 引擎，与任务管理器相同；内存是 QEMU 占用的物理内存；帧率是虚拟机窗口每秒显示的画面数，画面不变时会很低。",
                "CPU counts against the VM's processors; GPU is QEMU's busiest GPU engine, as Task Manager shows it; memory is what QEMU holds in RAM; the frame rate is the frames the VM's window shows a second, and stays low while nothing on screen changes.",
                "CPU は VM のプロセッサ数に対する割合です。GPU はタスク マネージャーと同じく QEMU の最も使用率の高い GPU エンジン、メモリは QEMU が使用している物理メモリ、フレームレートは VM のウィンドウが 1 秒間に表示するフレーム数で、画面が変わらない間は低くなります。");
        static (string, string, double) Percent(double? value) => value is double p ? (Math.Round(p).ToString(CultureInfo.InvariantCulture), "%", Math.Clamp(p, 0, 100)) : ("—", "", 0);
    }
}

public partial class MainWindow
{
    readonly DispatcherTimer monitorTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    VmMonitor? monitor;
    bool monitoring;

    /// <summary>
    /// Reads the selected VM once a second while the overview shows and the window is not minimised. Like the other
    /// things that run by themselves, left out where the caller says so (the interface's tests show readings of their own).
    /// </summary>
    void StartMonitor(bool run)
    {
        monitorTimer.Tick += async (_, _) => await ReadMonitor();
        vm.Monitor.Show(null, vm.Engine.SupportsFrameCount);
        if (run) monitorTimer.Start();
        Closed += (_, _) => { monitorTimer.Stop(); monitor?.Dispose(); monitor = null; };
    }

    async Task ReadMonitor()
    {
        if (monitoring || vm.Page != 0 || WindowState == WindowState.Minimized || !IsVisible) return;
        var c = vm.Selected;
        if (c == null) { monitor?.Dispose(); monitor = null; vm.Monitor.Show(null, false); return; }
        if (monitor?.Config != c) { monitor?.Dispose(); monitor = new VmMonitor(c, vm.Engine); }
        var reader = monitor;
        monitoring = true;
        try
        {
            var reading = await Task.Run(() => reader.Read(closing.Token));
            bool counted = await Task.Run(() => vm.Engine.SupportsFrameCount);
            if (reader == monitor && reader.Config == vm.Selected) vm.Monitor.Show(reading, counted);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException or System.ComponentModel.Win32Exception) { if (reader == monitor) vm.Monitor.Show(null, false); }
        finally { monitoring = false; }
    }
}
