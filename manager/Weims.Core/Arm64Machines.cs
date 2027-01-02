// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using static Weims.Core.Arm64Control;

namespace Weims.Core;

/// <summary>
/// Bridge the controller registry into Manager. reims-ctl owns vm.toml, disk format,
/// firmware and first boot. The separate sidecar holds Weims preferences and the
/// runtime record used by the existing Broker, USB and monitor services.
/// </summary>
public sealed class Arm64Machines(string runtime, string profile)
{
    public static string Registry(string profile) => Path.Combine(profile, "arm64", "config", "reims-ctl", "vms.toml");
    public static string Sidecar(string dir) => Path.GetFullPath(Path.Combine(dir, ".weims-arm64", "config.json"));
    ProcessStartInfo Command(params string[] args) =>
        Plan([..args, "--runtime", runtime, "--data-dir", profile], AppContext.BaseDirectory);

    public Task<string> RuntimeSummary(VmConfig vm)
    {
        // Keep prior guest logs readable when the runtime has been removed.
        static Task<string> Missing() => Task.FromResult(Text.Get(
            "ARM64 运行组件不完整，无法核对加速器。", "Incomplete ARM64 runtime. Cannot verify the accelerator.",
            "ARM64 ランタイムが不完全なため、アクセラレータを確認できません。"));
        if (string.IsNullOrWhiteSpace(runtime)) return Missing();
        try { return Arm64Control.RuntimeSummary(Command("list"), vm.DirectoryPath); }
        catch (FileNotFoundException) { return Missing(); }
    }

    public async Task<Guest[]> List() => ParseGuests(await RunHidden(Command("list")));

    public static VmConfig Project(Guest guest)
    {
        var settings = guest.Arm64 ?? throw new InvalidDataException(Text.Get(
            "需要包含 ARM64 管理功能的新版运行组件。", "Update the runtime for ARM64 management.", "ARM64 管理には新しいランタイムが必要です。"));
        if (settings.Bridged || !Path.IsPathFullyQualified(settings.Socket) || !Path.IsPathFullyQualified(settings.Disk))
            throw new InvalidDataException(Text.Get("此 ARM64 配置无法安全接入。", "Unsupported ARM64 profile.", "この ARM64 設定には対応していません。"));
        var path = Sidecar(guest.Dir);
        var vm = File.Exists(path) ? VmConfig.Load(path) :
            new VmConfig(path, new JsonObject { ["architecture"] = "arm64", ["display_name"] = guest.Name });
        if (!vm.IsArm64 || vm.Name != guest.Name)
            throw new InvalidDataException(Text.Get("ARM64 配置与所选虚拟机不匹配。", "ARM64 settings do not match this VM.", "ARM64 設定が VM と一致しません。"));
        vm.Disk = settings.Disk;
        vm.Cpus = settings.Cpus;
        vm.RootstockCpuLimit = settings.RootstockCpuLimit;
        vm.MemoryMiB = settings.MemoryMiB;
        vm.NetworkEnabled = settings.Network;
        vm.SshPort = settings.SshPort ?? 0;
        vm.AudioEnabled = settings.Audio;
        vm.Microphone = settings.Microphone;
        vm.Resolution = settings.Resolution;
        vm.Borderless = settings.Borderless;
        vm.ArmSource = guest;
        return vm;
    }

    // The controller's create command cannot select an input device. Explicitly
    // disable recording before the first start, just like new Intel VMs.
    public async Task<VmConfig> Initialize(string name)
    {
        var vm = Project(await Find(name));
        vm.Microphone = false;
        vm.FreePointer = true;
        await Save(vm);
        return vm;
    }

    public static void ConfigureInput(ProcessStartInfo plan, VmConfig vm)
    {
        var env = plan.Environment;
        env["WEIMS_ARM64_USB"] = "1";
        env["WEIMS_ARM64_TRACKPAD"] = vm.TrackpadGestures ? "1" : "0";
        env["REIMS_VGPU_WINDOW_TRACKPAD"] = "usb";
        env["REIMS_VGPU_WINDOW_FREE_POINTER"] = vm.FreePointer ? "1" : "0";
        env["REIMS_VGPU_WINDOW_BORDERLESS"] = vm.Borderless ? "1" : "0";
        env["WEIMS_WINDOW_PIXEL_SIZE"] = "1";
        env["VK_LOADER_LAYERS_DISABLE"] = "~implicit~";
        if (vm.SystemKeys != "host") env["REIMS_VGPU_WINDOW_SYSTEM_KEYS"] = vm.SystemKeys;
    }

    public async Task<Guest> Find(string name) => (await List()).SingleOrDefault(g => g.Name == name)
        ?? throw new InvalidOperationException(Text.Get("未找到所选 ARM64 虚拟机。", "No such ARM64 VM.", "ARM64 VM が見つかりません。"));

    static bool SamePath(string a, string b) =>
        Path.GetFullPath(a).Equals(Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    static void Match(VmConfig vm, Guest guest)
    {
        if (!vm.IsArm64 || vm.Name != guest.Name || !SamePath(vm.ConfigPath, Sidecar(guest.Dir))
            || guest.Arm64 is not { } settings || !SamePath(vm.Disk, settings.Disk))
            throw new InvalidOperationException(Text.Get("虚拟机路径或磁盘已变更，请刷新。", "VM path or disk changed. Refresh the library.", "VM パスまたはディスクが変更されました。一覧を更新してください。"));
    }

    public static string[] Changes(VmConfig vm, Settings before)
    {
        var args = new List<string>();
        void Add(string name, object value) { args.Add(name); args.Add(Convert.ToString(value, CultureInfo.InvariantCulture)!.ToLowerInvariant()); }
        if (before.Cpus != vm.Cpus) Add("--cpus", vm.Cpus);
        if (before.RootstockCpuLimit != vm.RootstockCpuLimit) Add("--rootstock-cpu-limit", vm.RootstockCpuLimit);
        if (before.MemoryMiB != vm.MemoryMiB) Add("--memory-gib", vm.MemoryMiB / 1024);
        if (before.Network != vm.NetworkEnabled) Add("--network", vm.NetworkEnabled);
        if ((before.SshPort ?? 0) != vm.SshPort) Add("--ssh-port", vm.SshPort);
        if (before.Audio != vm.AudioEnabled) Add("--audio", vm.AudioEnabled);
        if (before.Microphone != vm.Microphone) Add("--microphone", vm.Microphone);
        if (before.Resolution != vm.Resolution) Add("--resolution", vm.Resolution);
        if (before.Borderless != vm.Borderless) Add("--borderless", vm.Borderless);
        return [.. args];
    }

    // Opening the library never rewrites a VM. Only Save and Start apply edits.
    public async Task<Guest> Save(VmConfig vm)
    {
        vm.Validate();
        var guest = await Find(vm.Name);
        Match(vm, guest);
        if (guest.State != "stopped" || vm.ArmSource != null && vm.ArmSource.Arm64 != guest.Arm64)
            throw new InvalidOperationException(Text.Get("虚拟机正在运行或设置已变更，请刷新。", "VM running or settings changed. Refresh first.", "VM が実行中か設定が変更されました。更新してください。"));
        var changes = Changes(vm, guest.Arm64!);
        if (changes.Length > 0)
        {
            var edit = Command(["set", "--name", vm.Name, ..changes]);
            using var guard = await GuardTarget(edit, guest);
            await RunHidden(edit);
            guest = await Find(vm.Name);
            Match(vm, guest);
            if (Changes(vm, guest.Arm64!).Length > 0)
                throw new IOException(Text.Get("控制器没有应用全部设置，请刷新。", "Not all settings were applied. Refresh first.", "一部の設定が反映されませんでした。更新してください。"));
        }
        vm.ArmSource = guest;
        vm.Save();
        return guest;
    }

    public async Task<Guest> Start(VmConfig vm)
    {
        var guest = await Save(vm);
        var command = Command("start", "--name", vm.Name);
        using var guard = await GuardTarget(command, guest);
        await RunHidden(command);
        // Initial restore can restart QEMU. Bind only to the final process.
        for (var attempt = 0; ; attempt++)
        {
            var started = await Find(vm.Name);
            Match(vm, started);
            if (started.State == "running" && started.Pid is > 0)
            {
                await Bind(vm, started);
                return started;
            }
            if (attempt >= 19) throw new IOException(Text.Get("启动后未确认 ARM64 运行状态，请刷新并检查日志。",
                "ARM64 startup is unconfirmed. Refresh and check the log.", "起動を確認できません。一覧を更新してログを確認してください。"));
            await Task.Delay(500);
        }
    }

    // Never bind a process by numeric PID alone. Verify the binary and the VM's
    // QMP name while holding the process handle, then persist its creation time.
    public async Task Bind(VmConfig vm, Guest guest)
    {
        Match(vm, guest);
        if (guest.State != "running" || guest.Pid is not > 0) throw new InvalidOperationException("ARM64 VM is not running.");
        VerifyTarget(Command("shutdown", "--name", vm.Name), [guest]);
        using var process = Process.GetProcessById(guest.Pid.Value);
        _ = process.SafeHandle;
        var exe = Path.Combine(runtime, "qemu-system-aarch64.exe");
        if (!SamePath(process.MainModule!.FileName, exe)) throw new InvalidOperationException("Wrong ARM64 QEMU executable.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using (var qmp = await QmpClient.Connect(guest.Arm64!.Socket, timeout.Token))
            await qmp.VerifyName(vm.Name, timeout.Token);
        if (process.HasExited) throw new IOException("ARM64 QEMU exited during verification.");
        vm.ArmSource = guest;
        var run = Path.Combine(vm.DirectoryPath, "logs");
        if (!File.Exists(vm.ConfigPath)) vm.Save();
        JsonFiles.Write(vm.RuntimePath, new
        {
            pid = process.Id, executable = exe, started_utc = process.StartTime.ToUniversalTime().ToString("O"),
            qmp_socket = guest.Arm64.Socket, qmp_name = guest.Name, run_directory = run,
            accelerator = guest.Accelerator, network_enabled = guest.Arm64.Network
        });
        if (vm.IntegrationEnabled && guest.Arm64.Network) Integration.Supervise(vm, true);
    }

    public async Task<VmConfig> Resolve(Guest guest)
    {
        var vm = Project(guest);
        if (guest.State == "running")
        {
            var rt = VmService.Runtime(vm);
            if (rt == null || guest.Pid != rt["pid"]?.GetValue<int>() || !VmService.ProcessMatches(rt)
                || rt["qmp_socket"]?.GetValue<string>() != guest.Arm64!.Socket || rt["qmp_name"]?.GetValue<string>() != guest.Name)
                await Bind(vm, guest);
        }
        return vm;
    }

    public async Task<bool> Install(Guest guest)
    {
        var vm = await Resolve(guest);
        if (vm.NetworkEnabled && vm.IntegrationEnabled)
        {
            for (var attempt = 0; !Integration.Supervise(vm, true).Online; attempt++)
            {
                if (attempt >= 24) throw new IOException(Text.Get("集成组件未就绪。", "Broker not ready.", "連携コンポーネントが準備できていません。"));
                await Task.Delay(400);
            }
            await InstallMedia.Insert(vm);
            return true;
        }
        var plan = Command("tools-install", "--name", vm.Name);
        using var media = await GuardTarget(plan, guest);
        await RunHidden(plan);
        return false;
    }
}
