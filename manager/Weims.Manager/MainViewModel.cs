// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using Weims.Core;

namespace Weims.Manager;
public sealed class MainViewModel : Observable
{
    public string DataDirectory { get; }
    public string? Repo { get; }
    public ObservableCollection<VmConfig> Machines { get; } = new();
    public EngineSettings Engine { get; }
    VmConfig? selected; bool busy, canEdit, isRunning; int page; string status = Text.Get("请选择虚拟机", "Select a virtual machine", "仮想マシンを選択してください"), message = Text.Get("欢迎使用 Weims。导入已有虚拟机，或通过恢复镜像开始。", "Welcome to Weims. Import a VM or start with a recovery image.", "Weims へようこそ。VM をインポートするか、復元イメージから始めてください。"), details = "";
    public VmConfig? Selected { get => selected; set { if (Set(ref selected, value)) { Changed(nameof(HasVm)); Changed(nameof(ShowIntel)); Changed(nameof(ShowArm)); Changed(nameof(SelectedArm)); Changed(nameof(CpuChoices)); Changed(nameof(MemoryChoices)); Changed(nameof(Platform)); Changed(nameof(CanConfigure)); Changed(nameof(CanIntegrate)); ClipboardChanged(); SharesChanged(); PairingOpen = false; PairingDigits = ""; PairingPrompt = ""; } } }
    public bool ShowIntel => Selected?.IsArm64 != true;
    public bool ShowArm => Selected?.IsArm64 == true;
    public VmConfig? SelectedArm => ShowArm ? Selected : null;
    // Switching architectures must keep custom values, including those from older controllers.
    static int[] Presets(int[] choices, int? current) =>
        current is > 0 && !choices.Contains(current.Value) ? choices.Append(current.Value).Order().ToArray() : choices;

    public int[] CpuChoices => Presets(ShowArm ? [1, 2, 4, 6, 8, 12, Arm64Control.MaxCpus]
        : [2, 4, 6, 8, 12, 16, 24, 32, 48, 64], Selected?.Cpus);
    public int[] MemoryChoices => Presets([4096, 8192, 12288, 16384, 24576, 32768, 49152, 65536, 98304, 131072,
        ShowArm ? Arm64Control.RootstockMaxGiB * 1024 : 262144], Selected?.MemoryMiB);

    public string Platform => Selected?.IsArm64 != true ? "Windows · WHPX" : (Running ? Selected.ArmSource?.Accelerator : null) switch
    {
        "rootstock" => "Windows · Rootstock",
        "tcg" => "Windows · TCG",
        _ => "Windows · ARM64"
    };
    public bool HasVm => Selected != null;
    public bool Busy { get => busy; set { Set(ref busy, value); Changed(nameof(Available)); Changed(nameof(CanConfigure)); Changed(nameof(CanPower)); Changed(nameof(CanIntegrate)); Changed(nameof(CanPair)); Changed(nameof(CanStartPairing)); Changed(nameof(CanAnswerPairing)); } }
    public bool Available => !Busy;
    public bool CanEdit { get => canEdit; set { Set(ref canEdit, value); Changed(nameof(CanConfigure)); } }
    public bool CanConfigure => HasVm && CanEdit && !Busy;
    public bool CanPower => HasVm && isRunning && !Busy;
    /// <summary>The selected VM's QEMU runs: what the overview's status dot shows.</summary>
    public bool Running => isRunning;
    /// <summary>What the running VM takes of the host, as the overview shows it (MainWindow's MonitorActions fills it).</summary>
    public LiveFigures Monitor { get; } = new();
    void RunningChanged(bool running) { isRunning = running; Changed(nameof(Platform)); Changed(nameof(CanPower)); Changed(nameof(Running)); }
    public int Page { get => page; set => Set(ref page, value); }
    public string Status { get => status; set => Set(ref status, value); }
    public string Message { get => message; set => Set(ref message, value); }
    public string Details { get => details; set => Set(ref details, value); }
    // Guest Tools. Unlike the hardware settings these do not need a stopped VM: they never reach QEMU.
    string integrationStatus = "", integrationDetail = "", pairingDigits = "", pairingPrompt = ""; bool brokerOnline, pairingOpen;
    public bool CanIntegrate => HasVm && !Busy;
    public bool CanPair => HasVm && brokerOnline && !Busy;
    public bool CanStartPairing => CanPair && !PairingOpen;
    // The install image ships next to Manager; a build without it simply does not offer the button.
    public bool CanInstallTools => CanPair && File.Exists(InstallMedia.ImagePath(Selected!));
    /// <summary>What to do in macOS while the install disk is in the VM; empty otherwise.</summary>
    public string InstallPrompt { get => installPrompt; private set => Set(ref installPrompt, value); }
    string installPrompt = "";
    public bool InstallOpen => InstallPrompt != "";
    public bool ClipboardShared => Selected?.ClipboardMode == "text";
    /// <summary>Files cross with the clipboard. The setting only counts while the clipboard is shared at all.</summary>
    public bool FilesShared => Selected?.ClipboardFiles == true;
    public bool BrokerConnected { get; private set; }
    public string IntegrationStatus { get => integrationStatus; set => Set(ref integrationStatus, value); }
    public string IntegrationDetail { get => integrationDetail; set => Set(ref integrationDetail, value); }
    // Pairing is done by comparing a number: nothing is typed on either side.
    /// <summary>A pairing window is open on the broker.</summary>
    public bool PairingOpen { get => pairingOpen; private set { if (Set(ref pairingOpen, value)) Changed(nameof(CanStartPairing)); } }
    /// <summary>The four digits the helper in macOS is showing; empty until a helper has asked to pair.</summary>
    public string PairingDigits { get => pairingDigits; private set { if (Set(ref pairingDigits, value)) Changed(nameof(CanAnswerPairing)); } }
    public string PairingPrompt { get => pairingPrompt; private set => Set(ref pairingPrompt, value); }
    public bool CanAnswerPairing => PairingDigits != "" && !Busy;
    public void ClipboardChanged() { Changed(nameof(ClipboardShared)); Changed(nameof(FilesShared)); }
    // Shared folders. The rows are the selected VM's stored folders; what each one says about itself comes from the broker.
    public ObservableCollection<ShareRow> Shares { get; } = new();
    string uploadLimitText = "";
    public string UploadLimitText { get => uploadLimitText; set => Set(ref uploadLimitText, value); }
    /// <summary>Shows the selected VM's folders and upload limit as they are stored now.</summary>
    public void SharesChanged()
    {
        var stored = Selected?.Shares ?? [];
        if (!Shares.Select(r => r.Share).SequenceEqual(stored)) { Shares.Clear(); foreach (var share in stored) Shares.Add(new ShareRow(share)); }
        UploadLimitText = Selected?.UploadLimitMiB.ToString() ?? "";
    }
    static string ShareText(VmConfig c, bool running, BrokerState broker, ShareConfig share)
    {
        if (!c.NetworkEnabled) return Text.Get("已关闭网络", "Network off", "ネットワークがオフです");
        if (!c.IntegrationEnabled) return Text.Get("集成已关闭，没有共享", "Not shared: integration is off", "共有されていません：連携がオフです");
        if (!running || !broker.Online) return Text.Get("虚拟机运行时共享", "Shared while the VM runs", "VM の実行中に共有されます");
        return broker.Shares.FirstOrDefault(s => s.Name == share.Name) switch
        {
            { State: "mounted" } => Text.Get("已在 macOS 里挂载", "Mounted in macOS", "macOS にマウント済み"),
            { State: "failed" } failed => Text.Get("macOS 挂载失败：", "macOS could not mount it: ", "macOS でマウントできませんでした：") + failed.Error,
            { State: "ready" } => Text.Get("正在等待 macOS 挂载", "Waiting for macOS to mount it", "macOS でのマウントを待っています"),
            { Error: { } error } => error,
            _ => broker.Connected && !broker.HelperMounts ? Text.Get("macOS 里的 Guest Tools 是旧版本，不支持共享文件夹。它会自动更新；没有更新时请重新安装。", "Guest Tools in macOS is from before shared folders. It updates itself; if it does not, install it again.", "macOS の Guest Tools は、共有フォルダーに対応する前のバージョンです。自動的にアップデートされます。アップデートされない場合は、もう一度インストールしてください。")
                : Text.Get("等待 macOS 里的 Guest Tools 连接", "Waiting for Guest Tools in macOS to connect", "macOS の Guest Tools の接続を待っています")
        };
    }
    public MainViewModel(string data, string? repo)
    {
        DataDirectory = data; Repo = repo; Directory.CreateDirectory(data);
        var engineFile = Path.Combine(data, "engine.json");
        Engine = File.Exists(engineFile) ? JsonSerializer.Deserialize<EngineSettings>(File.ReadAllText(engineFile)) ?? new() : new();
        if (repo != null && string.IsNullOrEmpty(Engine.Qemu))
        {
            // In a source checkout with no saved settings, the runtime scripts/build.ps1 assembled.
            var built = Path.Combine(repo, "build", "preview", "runtime");
            if (!File.Exists(Path.Combine(built, "weims-runtime.json")))
                built = Path.Combine(repo, "build", "weims-runtime");
            Engine.Qemu = Path.Combine(built, "qemu-system-x86_64.exe"); Engine.RuntimeBin = built; Engine.Bios = Path.Combine(built, "pc-bios");
        }
        var library = Path.Combine(data, "library.json");
        if (File.Exists(library)) foreach (var path in JsonSerializer.Deserialize<string[]>(File.ReadAllText(library)) ?? [])
        { try { Add(path, false); } catch { Message = Text.Get("部分已登记配置无法读取，请重新导入。", "Some registered configurations could not be read. Please import them again.", "登録済みの構成の一部を読み込めませんでした。もう一度インポートしてください。"); } }
        // With several VMs, the one last run: most likely the one in use, or still running.
        Selected = VmService.MostRecentlyRun(Machines);
        if (Machines.Count == 0 && !File.Exists(Engine.Qemu)) Page = 5;
    }
    public void Add(string path, bool save = true)
    {
        var c = VmConfig.Load(path);
        if (c.IsArm64) throw new InvalidDataException(Text.Get("请刷新列表以载入此配置下的 ARM64 虚拟机。", "Refresh the library to load this profile’s ARM64 VMs.", "一覧を更新して、このプロファイルの ARM64 VM を読み込んでください。"));
        if (c.Data["lane"] != null && c.Data["lane"]!.GetValue<string>() != "reims-graphics-pci") throw new InvalidDataException(Text.Get("这是旧图形通道配置。请先迁移 OpenCore 和磁盘，再导入新通道配置。", "This configuration uses the old graphics path. Migrate OpenCore and the disk before importing it.", "この構成は古いグラフィックス経路を使っています。インポートする前に OpenCore とディスクを移行してください。"));
        c.Validate();
        var existing = Machines.FirstOrDefault(x => x.ConfigPath.Equals(c.ConfigPath, StringComparison.OrdinalIgnoreCase));
        if (existing != null) Selected = existing;
        else { Machines.Add(c); Selected = c; }
        if (save) SaveLibrary();
    }
    public Arm64Machines Arm => new(Engine.RuntimeBin, DataDirectory);

    // Keep the controller as the sole ARM64 registry. Reading the list does not
    // migrate Intel library entries or rewrite stopped VM configuration.
    public async Task ReloadArm(string? preferred = null, bool first = false)
    {
        if (!File.Exists(Arm64Machines.Registry(DataDirectory)) && !Machines.Any(x => x.IsArm64)) return;
        var wanted = Selected?.ConfigPath;
        var items = new List<VmConfig>();
        if (File.Exists(Arm64Machines.Registry(DataDirectory)))
        {
            foreach (var guest in await Arm.List())
            {
                if (guest.Arm64 == null || guest.State is not ("running" or "stopped")) continue;
                try { items.Add(await Arm.Resolve(guest)); }
                catch (Exception e) when (e is InvalidDataException or IOException or JsonException or InvalidOperationException
                    or UnauthorizedAccessException or System.ComponentModel.Win32Exception or OperationCanceledException)
                {
                    Message = $"{guest.Name} · {e.Message}";
                }
            }
        }
        foreach (var previous in Machines.Where(x => x.IsArm64).ToList()) Machines.Remove(previous);
        foreach (var item in items) Machines.Add(item);
        Selected = items.FirstOrDefault(x => x.Name == preferred)
            ?? (first ? null : Machines.FirstOrDefault(x => x.ConfigPath == wanted))
            ?? VmService.MostRecentlyRun(Machines);
        if (preferred != null && Selected?.Name == preferred) Page = 0;
    }

    public void SaveLibrary() => JsonFiles.Write(Path.Combine(DataDirectory, "library.json"), Machines.Where(x => x.IsIntel).Select(x => x.ConfigPath).ToArray());
    public void SaveEngine() { Engine.Validate(); JsonFiles.Write(Path.Combine(DataDirectory, "engine.json"), Engine); }
    public async Task Refresh()
    {
        if (Selected == null) { Status = Text.Get("未选择虚拟机", "No VM selected", "VM が選択されていません"); CanEdit = false; RunningChanged(false); brokerOnline = false; BrokerConnected = false; Changed(nameof(CanPair)); Changed(nameof(CanStartPairing)); Changed(nameof(CanInstallTools)); IntegrationStatus = ""; IntegrationDetail = ""; InstallPrompt = ""; PairingOpen = false; PairingDigits = ""; PairingPrompt = ""; return; }
        var current = Selected;
        var state = await VmService.State(current);
        if (Selected != current) return;
        var accelerator = state.Running && current.IsArm64 ? current.ArmSource?.Accelerator switch
        {
            "rootstock" => " · Rootstock",
            "tcg" => Text.Get(" · TCG 回退", " · TCG fallback", " · TCG に切替"),
            _ => ""
        } : "";
        Status = state.Label + accelerator; CanEdit = state.CanEdit; RunningChanged(state.Running);
        // Looking at the state is also what brings a missing broker back: there is no resident supervisor.
        // Off the UI thread, because it may have to start a process.
        var broker = await Task.Run(() => Integration.Supervise(current, state.Running));
        if (Selected != current) return;
        brokerOnline = broker.Online; BrokerConnected = broker.Connected; Changed(nameof(CanPair)); Changed(nameof(CanStartPairing)); Changed(nameof(CanInstallTools));
        // The helper has paired and unmounted the install volume: unplug the disk. The broker never talks to QMP.
        if (await InstallMedia.Collect(current, broker))
            Message = Text.Get("Guest Tools 已安装并配对，安装盘已从虚拟机移除。", "Guest Tools are installed and paired. The install disk was removed from the VM.", "Guest Tools がインストールされ、ペアリングされました。インストールディスクは VM から取り外されました。");
        if (Selected != current) return;
        InstallPrompt = broker.Online && broker.InstallOpen && !broker.InstallMediaEjected
            ? Text.Get("安装盘“Weims Guest Tools”已插入虚拟机。请在 macOS 里打开它，双击“Install Weims Guest Tools”。不需要输入任何东西，10 分钟内有效。",
                "The install disk \"Weims Guest Tools\" is in the VM. In macOS, open it and double-click \"Install Weims Guest Tools\". Nothing has to be typed. It is good for 10 minutes.",
                "インストールディスク「Weims Guest Tools」が VM に挿入されています。macOS でこのディスクを開き、「Install Weims Guest Tools」をダブルクリックしてください。入力は不要です。10 分間有効です。")
            : "";
        IntegrationStatus = !current.NetworkEnabled ? Text.Get("网络已关闭，Guest Tools 暂停连接。", "Network off. Guest Tools cannot connect.", "ネットワークがオフのため Guest Tools は接続できません。")
            : !current.IntegrationEnabled ? Text.Get("集成：关闭", "Integration: off", "連携：オフ")
            : !state.Running ? Text.Get("集成：已开启，随虚拟机启动", "Integration: on, starts with the VM", "連携：オン、VM の起動時に開始します") : broker.Label;
        IntegrationDetail = !current.IntegrationEnabled || !broker.Online ? ""
            : broker.PairedUsers.Count == 0 ? Text.Get("尚未与 macOS 里的 Guest Tools 配对。", "Not paired with Guest Tools in macOS yet.", "macOS の Guest Tools とはまだペアリングされていません。")
            : Text.Get("已配对的 macOS 用户：", "Paired macOS users: ", "ペアリング済みの macOS ユーザー：") + string.Join(Text.Get("、", ", ", "、"), broker.PairedUsers);
        // Something that did not cross the clipboard, or how far a transfer of copied files is.
        if (IntegrationDetail != "" && broker.Note is { Length: > 0 } note) IntegrationDetail += "\n" + note;
        foreach (var row in Shares) row.State = ShareText(current, state.Running, broker, row.Share);
        PairingOpen = broker.Online && broker.PairingOpen;
        PairingDigits = PairingOpen ? broker.PairingDigits ?? "" : "";
        PairingPrompt = !PairingOpen ? ""
            : PairingDigits == "" ? Text.Get("正在等待 macOS。请在 macOS 菜单栏点 Weims Guest Tools 的图标，选“与宿主配对”。", "Waiting for macOS. In the macOS menu bar, click the Weims Guest Tools icon and choose Pair with Host.", "macOS を待っています。macOS のメニューバーで Weims Guest Tools のアイコンをクリックし、「Pair with Host」を選んでください。")
            : Text.Get($"macOS 用户 {broker.PairingUser} 请求配对。macOS 里显示的也是这个数字吗？", $"macOS user {broker.PairingUser} asks to pair. Does macOS show this same number?", $"macOS ユーザー {broker.PairingUser} がペアリングを求めています。macOS にも同じ番号が表示されていますか？");
    }
}

/// <summary>One shared folder in Manager's list.</summary>
public sealed class ShareRow(ShareConfig share) : Observable
{
    string state = "";
    public ShareConfig Share { get; } = share;
    public string Name => Share.Name;
    public string Path => Share.Path;
    public bool ReadOnly => Share.ReadOnly;
    public string State { get => state; set => Set(ref state, value); }
}
