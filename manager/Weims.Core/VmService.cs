// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace Weims.Core;

public sealed record VmState(bool CanEdit, bool Running, string Label);

public static class VmService
{
    public static JsonObject? Runtime(VmConfig c) => File.Exists(c.RuntimePath) ? JsonNode.Parse(File.ReadAllText(c.RuntimePath))?.AsObject() : null;
    public static bool ProcessMatches(JsonObject rt)
    {
        try
        {
            using var p = Process.GetProcessById(rt["pid"]!.GetValue<int>());
            if (p.HasExited) return false;
            if (!string.Equals(Path.GetFullPath(p.MainModule!.FileName), Path.GetFullPath(rt["executable"]!.GetValue<string>()), StringComparison.OrdinalIgnoreCase)) return false;
            return rt["started_utc"] is null || Math.Abs((p.StartTime.ToUniversalTime() - DateTime.Parse(rt["started_utc"]!.GetValue<string>()).ToUniversalTime()).TotalSeconds) < 2;
        } catch (ArgumentException) { return false; }
    }
    /// <summary>
    /// When the VM was last started, from the runtime record its launch leaves beside the configuration (kept after
    /// the VM stops); the record's own time when it names none. Null for a VM never started or an unreadable record.
    /// </summary>
    public static DateTime? LastStarted(VmConfig c)
    {
        try
        {
            if (!File.Exists(c.RuntimePath)) return null;
            if (Runtime(c)?["started_utc"] is JsonValue v && v.TryGetValue<string>(out var text)
                && DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var started))
                return started;
            return File.GetLastWriteTimeUtc(c.RuntimePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return null; }
    }

    /// <summary>The VM started most recently; the first one when none has been started.</summary>
    public static VmConfig? MostRecentlyRun(IReadOnlyList<VmConfig> machines) =>
        machines.Select((c, i) => (c, i, started: LastStarted(c))).OrderByDescending(x => x.started ?? DateTime.MinValue).ThenBy(x => x.i).Select(x => x.c).FirstOrDefault();

    public static string RuntimeName(VmConfig c, JsonObject rt) => rt["qmp_name"]?.GetValue<string>() ?? "reims-" + Path.GetFileName(c.DirectoryPath);
    static string? RuntimeSocket(JsonObject? rt) => rt?["qmp_socket"] is JsonValue v && v.TryGetValue<string>(out var path) && path.Length > 0 ? path : null;
    // A VM started by this version records its Unix socket. A record without one comes from an older
    // version whose QEMU listens on loopback TCP; keep managing that VM until it is restarted.
    // QEMU serves one QMP client at a time. Inside this process the users of one VM (the status poll,
    // shutdown, the install image) therefore take turns instead of one timing out behind another.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> qmpTurns = new(StringComparer.OrdinalIgnoreCase);
    static async Task<QmpClient> ConnectQmp(VmConfig c, JsonObject rt, CancellationToken token)
    {
        var turn = qmpTurns.GetOrAdd(c.ConfigPath, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(token);
        try
        {
            var qmp = await (RuntimeSocket(rt) is { } socket ? QmpClient.Connect(socket, token) : QmpClient.Connect(rt["qmp_port"]?.GetValue<int>() ?? c.QmpPort, token));
            qmp.Released = () => turn.Release();
            return qmp;
        }
        catch { turn.Release(); throw; }
    }
    /// <summary>A QMP connection to this VM's running QEMU, checked to be the one this VM started.</summary>
    internal static async Task<QmpClient> OpenQmp(VmConfig c, CancellationToken token)
    {
        var rt = Runtime(c) ?? throw new IOException(Text.Get("没有运行记录。", "No runtime record.", "実行記録がありません。"));
        if (!ProcessMatches(rt)) throw new IOException(Text.Get("虚拟机已停止。", "The VM has stopped.", "VM は停止しました。"));
        var qmp = await ConnectQmp(c, rt, token);
        try { await qmp.VerifyName(RuntimeName(c, rt), token); return qmp; }
        catch { qmp.Dispose(); throw; }
    }
    public static async Task<VmState> State(VmConfig c)
    {
        try
        {
            var rt = Runtime(c);
            if (rt == null || !ProcessMatches(rt)) return new(true, false, Text.Get("已停止", "Stopped", "停止"));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var qmp = await ConnectQmp(c, rt, timeout.Token);
            await qmp.VerifyName(RuntimeName(c, rt), timeout.Token);
            var status = (await qmp.Execute("query-status", timeout.Token))?["status"]?.GetValue<string>();
            return new(false, true, status == "running" ? Text.Get("运行中", "Running", "実行中") : status == "shutdown" ? Text.Get("系统已关机 · 可停止进程", "Guest shut down · Process can be stopped", "ゲストはシステム終了済み · プロセスを停止できます") : "QEMU：" + status);
        } catch { return new(false, false, Text.Get("状态未知 · 为保护磁盘已锁定操作", "Unknown state · Operations locked to protect the disk", "状態不明 · ディスクを保護するため操作をロック中")); }
    }
    public static async Task RequireStopped(VmConfig c)
    {
        if (!(await State(c)).CanEdit) throw new InvalidOperationException(Text.Get("请先让虚拟机关机，再修改或启动。", "Shut down the VM before editing or starting.", "編集や起動の前に VM をシステム終了してください。"));
    }
    public static async Task Power(VmConfig c, string command)
    {
        if (command is not ("system_powerdown" or "quit")) throw new ArgumentException(Text.Get("不支持的电源操作。", "Unsupported power operation.", "対応していない電源操作です。"));
        var rt = Runtime(c) ?? throw new IOException(Text.Get("没有运行记录。", "No runtime record.", "実行記録がありません。"));
        if (!ProcessMatches(rt)) throw new IOException(Text.Get("虚拟机已停止。", "The VM has stopped.", "VM は停止しました。"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var qmp = await ConnectQmp(c, rt, timeout.Token);
        await qmp.VerifyName(RuntimeName(c, rt), timeout.Token);
        await qmp.Execute(command, timeout.Token);
    }
    /// <summary>Asks the running VM's display windows to enter full screen, or to leave it (VmWindow).</summary>
    public static void ToggleFullScreen(VmConfig c)
    {
        var rt = Runtime(c);
        if (rt == null || !ProcessMatches(rt)) throw new IOException(Text.Get("虚拟机已停止。", "The VM has stopped.", "VM は停止しました。"));
        if (VmWindow.Ask(rt["pid"]!.GetValue<int>(), VmWindow.FullScreen.Toggle) == 0) throw new IOException(Text.Get("没有找到虚拟机的显示窗口。", "The VM's display window was not found.", "VM の表示ウィンドウが見つかりません。"));
    }
    /// <summary>Ask macOS to quit apps and shut down, preserving save prompts. Only the request is acknowledged.</summary>
    public static async Task Shutdown(VmConfig c)
    {
        var rt = Runtime(c) ?? throw new IOException(Text.Get("没有运行记录。", "No runtime record.", "実行記録がありません。"));
        if (!ProcessMatches(rt)) throw new IOException(Text.Get("虚拟机已停止。", "The VM has stopped.", "VM は停止しました。"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var qmp = await ConnectQmp(c, rt, timeout.Token);
        await qmp.VerifyName(RuntimeName(c, rt), timeout.Token);
        if (qmp.QemuVersion >= new Version(11, 2))
        {
            // Match reims-ctl's graceful stop on the 2.0 runtime. QEMU queues each transition
            // and the reverse releases in virtual time. Never enqueue delayed keys on a paused VM.
            var status = await qmp.Execute("query-status", timeout.Token);
            if (status?["status"]?.GetValue<string>() != "running")
                throw new IOException(Text.Get("虚拟机未在运行，未发送关机按键。", "The VM is not running. No shutdown keys were sent.", "VM が実行中ではないため、システム終了のキーを送信しませんでした。"));
            var chord = new JsonArray();
            foreach (var key in new[] { "ctrl", "alt", "meta_l", "power" })
                chord.Add(new JsonObject { ["type"] = "qcode", ["data"] = key });
            await qmp.Execute("send-key", new JsonObject { ["keys"] = chord, ["hold-time"] = 200 }, timeout.Token);
            return;
        }
        // Keep the previously tested key hold on older QEMU builds.
        await qmp.Execute("input-send-event", Keys(true, "ctrl", "alt", "meta_l"), timeout.Token);
        try
        {
            await qmp.Execute("input-send-event", Keys(true, "power"), timeout.Token);
            await Task.Delay(ShutdownKeyHold, timeout.Token);
        }
        finally
        {
            // Always let the keys go; a guest left with modifiers held is hard to use.
            using var release = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await qmp.Execute("input-send-event", Keys(false, "power", "meta_l", "alt", "ctrl"), release.Token);
        }
    }
    /// <summary>
    /// Asks macOS to shut down at once, through the guest's graphics drivers: QEMU's reims-graphics-pci passes the
    /// request on (its x-stop-request, upstream's STOP_REQUEST), the drivers make it known, and launchd runs macOS's
    /// own <c>/sbin/shutdown -h now</c>. Every app quits without being asked about unsaved documents; the file
    /// systems are unmounted and the guest powers off as at any shutdown. It also reaches a macOS that takes no
    /// keys, as in Setup Assistant. QEMU refuses it where the guest's drivers do not take it: drivers older than
    /// the runtime's, a guest that has not booted yet, or a runtime without it (EngineSettings.SupportsStopRequest).
    /// In the first boot with the runtime's drivers QEMU takes it and nothing happens: the drivers write launchd's job in
    /// that boot, and launchd reads its jobs only at its start, so the job runs from the next boot on.
    /// </summary>
    public static async Task ShutdownNow(VmConfig c)
    {
        var rt = Runtime(c) ?? throw new IOException(Text.Get("没有运行记录。", "No runtime record.", "実行記録がありません。"));
        if (!ProcessMatches(rt)) throw new IOException(Text.Get("虚拟机已停止。", "The VM has stopped.", "VM は停止しました。"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var qmp = await ConnectQmp(c, rt, timeout.Token);
        await qmp.VerifyName(RuntimeName(c, rt), timeout.Token);
        try { await qmp.Execute("qom-set", StopRequest(), timeout.Token); }
        catch (IOException e) when (e.Message.Contains("takes no stop request", StringComparison.Ordinal) || e.Message.Contains("x-stop-request", StringComparison.Ordinal))
        {
            throw new IOException(Text.Get("macOS 里的图形驱动不接受立即关机的请求：虚拟机可能还没进入 macOS，或者驱动比运行组件旧（更新运行组件后要重启一次虚拟机）。请改用“关机”。",
                "macOS's graphics drivers do not take a request to shut down now: the VM may not have reached macOS yet, or its drivers are older than the runtime (after a runtime update the VM must start once more). Use Shut Down instead.",
                "macOS のグラフィックスドライバーが、今すぐシステム終了する要求を受け付けません：VM がまだ macOS を起動していないか、ドライバーがランタイムより古い可能性があります（ランタイムのアップデート後は、VM をもう一度起動する必要があります）。代わりに「システム終了」を使ってください。"), e);
        }
    }
    /// <summary>The QMP arguments of the request ShutdownNow makes, of the display device LaunchPlan names gfx.</summary>
    public static JsonObject StopRequest() => new() { ["path"] = "/machine/peripheral/gfx", ["property"] = "x-stop-request", ["value"] = true };
    // Longer than macOS's 0.35 s debounce, shorter than the 1.5 s after which a held power key means something else.
    static readonly TimeSpan ShutdownKeyHold = TimeSpan.FromSeconds(1);
    static JsonObject Keys(bool down, params string[] qcodes)
    {
        var events = new JsonArray();
        foreach (var q in qcodes)
            events.Add(new JsonObject { ["type"] = "key", ["data"] = new JsonObject { ["down"] = down, ["key"] = new JsonObject { ["type"] = "qcode", ["data"] = q } } });
        return new JsonObject { ["events"] = events };
    }
    public static async Task StopAfterShutdown(VmConfig c)
    {
        var rt = Runtime(c);
        if (rt == null || !ProcessMatches(rt)) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var qmp = await ConnectQmp(c, rt, timeout.Token);
        await qmp.VerifyName(RuntimeName(c, rt), timeout.Token);
        var status = (await qmp.Execute("query-status", timeout.Token))?["status"]?.GetValue<string>();
        if (status != "shutdown") throw new IOException(Text.Get("请先在 macOS 中正常关机，确认关机后再停止进程。", "Shut down macOS first. Stop only releases a guest confirmed shut down.", "先に macOS をシステム終了してください。プロセスを停止できるのは、システム終了が確認された後だけです。"));
        await qmp.Execute("quit", timeout.Token);
    }
    public static void CheckPorts(VmConfig c)
    {
        // SSH forwarding is the only TCP listener left. The qmp_port key is kept for older versions and is not probed.
        if (!c.NetworkEnabled) return;
        int port = c.SshPort;
        var listener = new TcpListener(IPAddress.Loopback, port);
        try { listener.Server.ExclusiveAddressUse = true; listener.Start(); }
        catch (SocketException) { throw new IOException(Text.Get($"本机端口 {port} 已被占用，请修改网络设置。", $"Local port {port} is in use. Change the network settings.", $"ローカルポート {port} は使用中です。ネットワーク設定を変更してください。")); }
        finally { listener.Stop(); }
    }
    public static async Task<string> Start(VmConfig c, EngineSettings engine, string osk, string launcher)
    {
        if (c.IsArm64) throw new InvalidOperationException("ARM64 requires reims-ctl.");
        Directory.CreateDirectory(Path.GetDirectoryName(c.ConfigPath)!);
        using var launchLock = new FileStream(Path.Combine(Path.GetDirectoryName(c.ConfigPath)!, "manager-launch.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        osk = LaunchPlan.ResolveOsk(osk);
        await RequireStopped(c); CheckPorts(c);
        var run = Path.Combine(c.DirectoryPath, "logs", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        var name = "weims-" + Guid.NewGuid().ToString("N");
        var plan = LaunchPlan.Build(c, engine, run, osk, name);
        // RequireStopped has confirmed the previous QEMU is gone, so its leftover socket file can be removed.
        QmpEndpoint.Prepare(plan.QmpSocket, RuntimeSocket(Runtime(c)));
        c.Save(); Directory.CreateDirectory(run);
        var args = plan.Arguments.Select(a => a.StartsWith("isa-applesmc,osk=") ? "isa-applesmc,osk=<redacted>" : a).ToArray();
        var file = Path.Combine(run, "command.json");
        JsonFiles.Write(file, new { executable = engine.Qemu, arguments = args, runtime = c.RuntimePath, run_directory = run, qmp_socket = plan.QmpSocket, qmp_name = name });
        var env = new Dictionary<string,string>(plan.Environment) { ["WEIMS_OSK"] = osk };
        using var startupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await ProcessRunner.Run(engine.PowerShell, new[] { "-NoProfile", "-NonInteractive", "-File", launcher, "-Plan", file }, env, startupTimeout.Token, captureOutput: false); }
        catch (IOException e) { throw new IOException(Text.Get("虚拟机启动失败，请查看：", "VM startup failed. See: ", "VM の起動に失敗しました。次を確認してください：") + Path.Combine(run, "stderr.log"), e); }
        // Guest Tools are optional. The VM is already running here, and a broker that cannot be started must
        // not turn a successful start into a failure; whoever polls the state will try again.
        if (c.IntegrationEnabled && c.NetworkEnabled)
            try { Integration.StartBroker(c); }
            catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
            { try { File.AppendAllText(Path.Combine(run, "broker.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} not started: {e.Message}{Environment.NewLine}"); } catch (IOException) { } }
        return run;
    }
}

public static class ProcessRunner
{
    public static async Task<string> Run(string exe, IEnumerable<string> args, IReadOnlyDictionary<string,string>? environment = null, CancellationToken token = default, bool captureOutput = true)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = captureOutput, RedirectStandardError = captureOutput };
        foreach (var a in args) info.ArgumentList.Add(a);
        if (environment != null) foreach (var v in environment) info.Environment[v.Key] = v.Value;
        using var process = Process.Start(info) ?? throw new IOException(Text.Get("无法运行：", "Cannot run: ", "実行できません：") + exe);
        var output = captureOutput ? process.StandardOutput.ReadToEndAsync(token) : Task.FromResult("");
        var error = captureOutput ? process.StandardError.ReadToEndAsync(token) : Task.FromResult("");
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException) { try { process.Kill(true); await process.WaitForExitAsync(); } catch { } throw; }
        string o = await output, e = await error;
        if (process.ExitCode != 0) throw new IOException(Text.Get($"{Path.GetFileName(exe)} 退出码 {process.ExitCode}\n", $"{Path.GetFileName(exe)} exited with code {process.ExitCode}\n", $"{Path.GetFileName(exe)} が終了コード {process.ExitCode} で終了しました\n") + e + o);
        return o;
    }
}
