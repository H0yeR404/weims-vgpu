// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Weims.Core;

namespace Weims.Manager;
public partial class MainWindow : Window
{
    readonly MainViewModel vm;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    bool refreshing;
    public string[] ResolutionChoices { get; } = ["1280x800", "1440x900", "1600x900", "1920x1080", "1920x1200", "2048x1152", "2560x1440", "2560x1600", "3440x1440", "3840x2160"];
    public IReadOnlyList<MacModel.Choice> MacModelChoices => MacModel.Choices;
    public MainWindow(MainViewModel model, bool detectOnLoad = true)
    {
        vm = model;
        var app = (App)Application.Current; app.LoadTheme(vm.DataDirectory);
        InitializeComponent(); DataContext = vm; LanguagePicker.SelectedIndex = PickerIndex(Text.Current);
        ShowThemeChoice();
        ChannelPicker.SelectedValue = ReleaseChannel.Read(vm.DataDirectory, VersionNumber);
        AutoUpdateCheck.IsChecked = AutomaticUpdateCheck.Enabled(vm.DataDirectory);
        updateTimer.Tick += async (_, _) => await CheckUpdatesQuietly();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.Page)) FollowUpdateDot(); };
        // What runs by itself as the window opens, the environment's detection and the update check, is left out where
        // the caller says so (the interface's tests).
        Loaded += async (_, _) => { UpdateCapability(); await vm.Refresh(); timer.Start(); if (detectOnLoad) { await Work(async () => { await DetectEnvironment(); await vm.ReloadArm(first: true); }); automaticUpdateChecks = true; FollowAutomaticChecks(); await CheckUpdatesQuietly(); } };
        timer.Tick += async (_, _) => { if (refreshing || vm.Busy) return; refreshing = true; try { await vm.Refresh(); } finally { refreshing = false; Pace(); } };
        Closed += (_, _) => { timer.Stop(); updateTimer.Stop(); closing.Cancel(); setupCancellation?.Cancel(); updateCancellation?.Cancel(); };
        RefreshUpdateText(); RefreshRuntimeSummary();
        vm.Engine.PropertyChanged += (_, e) =>
        {
            environmentReport = null; RefreshRuntimeSummary();
            if (e.PropertyName == nameof(EngineSettings.Qemu)) UpdateTrackpadCapability();
        };
        StartMonitor(detectOnLoad);
        StartUsb(detectOnLoad);
        // The picture fills the window to its rounded corners, square when maximised.
        Stage.SizeChanged += (_, _) => RoundStage();
        StateChanged += (_, _) => RoundStage();
    }
    void RoundStage()
    {
        double radius = WindowState == WindowState.Maximized ? 0 : 11;
        Stage.Clip = new RectangleGeometry(new Rect(Stage.RenderSize), radius, radius);
        Frame.CornerRadius = new CornerRadius(radius + 1);
    }
    async Task Work(Func<Task> work)
    {
        if (vm.Busy) return; vm.Busy = true;
        try { await work(); }
        catch (Exception e) { vm.Message = Text.Get("操作未完成：", "Operation incomplete: ", "操作が完了していません：") + e.Message; ConfirmDialog.Tell(this, Text.Get("请检查", "Please check", "確認してください"), e.Message); }
        finally { vm.Busy = false; await vm.Refresh(); Pace(); }
    }
    // While a pairing is under way the number should appear promptly, so the state is looked at every second instead of every five.
    void Pace() => timer.Interval = TimeSpan.FromSeconds(vm.PairingOpen || vm.InstallOpen ? 1 : 5);
    VmConfig Current() => vm.Selected ?? throw new InvalidOperationException(Text.Get("请先导入或创建虚拟机。", "Import or create a virtual machine first.", "先に仮想マシンをインポートまたは作成してください。"));
    bool HasErrors(DependencyObject obj)
    {
        if (Validation.GetHasError(obj)) return true;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(obj); i++) if (HasErrors(VisualTreeHelper.GetChild(obj, i))) return true;
        return false;
    }
    void EnsureValidFields() { if (HasErrors(this)) throw new InvalidDataException(Text.Get("请修正红框中的输入；端口必须是整数。", "Correct the highlighted fields; ports must be integers.", "強調表示された項目を修正してください。ポートは整数で指定する必要があります。")); }
    void UpdateTrackpadCapability()
    {
        // An old runtime shows an unchecked switch without writing false into the VM's preferences.
        bool trackpad = vm.Engine.SupportsTrackpadGestures;
        TrackpadGestures.IsEnabled = trackpad;
        if (trackpad) TrackpadGestures.SetBinding(CheckBox.IsCheckedProperty, "Selected.TrackpadGestures");
        else TrackpadGestures.ClearValue(CheckBox.IsCheckedProperty);
        TrackpadHint.SetResourceReference(TextBlock.TextProperty, trackpad ? "TrackpadDetail" : "TrackpadUnavailable");
    }
    void UpdateCapability()
    {
        FreePointer.IsEnabled = vm.Engine.SupportsFreePointer;
        UpdateTrackpadCapability();
        SystemKeys.IsEnabled = vm.Engine.SupportsSystemKeys;
        SystemKeysHint.SetResourceReference(TextBlock.TextProperty, SystemKeys.IsEnabled ? "K5" : "K6");
        FullScreenButton.Visibility = vm.Engine.SupportsFullScreen ? Visibility.Visible : Visibility.Collapsed;
        ShutdownNowButton.Visibility = vm.Engine.SupportsStopRequest ? Visibility.Visible : Visibility.Collapsed;
        string keys = vm.Engine.SupportsSuperKey
            ? Text.Get("鼠标在虚拟机画面内时 Win 键交给 macOS（即 Command 键），其余 Windows 快捷键照常可用", "while the pointer is inside the VM the Windows key goes to macOS as Command, and Windows keeps its other shortcuts", "ポインターが VM 内にある間は Windows キーが Command キーとして macOS に渡り、そのほかの Windows のショートカットはそのまま使えます")
            : Text.Get("Windows 快捷键照常可用", "Windows keeps its shortcuts", "Windows のショートカットはそのまま使えます");
        PointerHint.Text = FreePointer.IsEnabled ? Text.Get("开启后鼠标可直接移出窗口，", "When on, the pointer moves freely in and out of the window; ", "オンにすると、ポインターがウィンドウを自由に出入りでき、") + keys + Text.Get("；关闭后点击窗口捕获键盘和鼠标，按 Ctrl+Alt+Win 释放。游戏需要关闭此项才能使用相对鼠标。", ". When off, a click captures keyboard and pointer and Ctrl+Alt+Win releases them. Games need it off to get relative mouse motion.", "。オフにすると、クリックでキーボードとポインターがキャプチャされ、Ctrl+Alt+Win で解放されます。ゲームで相対的なマウス移動を使うには、オフにする必要があります。") : Text.Get("当前运行组件是上游原版，没有自由鼠标。点击窗口捕获键盘和鼠标，按 Ctrl+Alt+Win 释放。用“一键准备运行环境”可安装带自由鼠标的运行组件。", "This runtime is upstream's own and has no free pointer. A click captures keyboard and pointer; Ctrl+Alt+Win releases them. One-click setup installs the runtime that has it.", "このランタイムは上流のもので、フリーポインターがありません。クリックするとキーボードとポインターがキャプチャされ、Ctrl+Alt+Win で解放されます。「ワンクリックセットアップ」で、フリーポインターのあるランタイムをインストールできます。");
        _ = ShowMacModel();
    }
    // Which Mac the selected VM presents is read out of its boot image, the one place that holds it.
    async Task ShowMacModel()
    {
        var c = vm.Selected; string? model = null;
        if (c?.IsArm64 == true) return;
        MacModelPicker.Items.Refresh();
        if (c != null) try { model = await Task.Run(() => BootImage.Read(c.OpenCore).Model); } catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { }
        if (c != vm.Selected) return;
        var known = MacModel.Find(model); bool own = c?.BootSet == VmConfig.OwnBootFiles;
        MacModelPicker.SelectedItem = shownMacModel = known;
        MacModelPicker.IsEnabled = MacModelButton.IsEnabled = model != null && !own;
        MacModelNow.Text = c == null ? ""
            : own ? Text.Get("此虚拟机用的是你自己提供的引导文件，机型请在你的 OpenCore 配置里改。", "This VM runs on boot files of your own; change the model in your OpenCore configuration.", "この VM は自分の起動ファイルで動作しています。機種は OpenCore の構成で変更してください。")
            : model == null ? Text.Get("读不出此虚拟机引导镜像里的机型。", "The model could not be read from this VM's boot image.", "この VM の起動イメージから機種を読み取れませんでした。")
            : Text.Get("现在是：", "Now: ", "現在：") + (known?.Name ?? model) + (vm.Engine.SupportsMacModels ? "" : Text.Get("。当前运行组件只能生成 iMac 的引导镜像，更新运行组件后才能选 MacBook Pro。", ". This runtime makes boot images for the iMac alone; update the runtime to choose the MacBook Pro.", "。このランタイムは iMac 用の起動イメージしか作成できません。MacBook Pro を選ぶには、ランタイムをアップデートしてください。"));
    }
    MacModel.Choice? shownMacModel;
    async void SwitchMacModel(object sender, RoutedEventArgs e)
    {
        if (vm.Busy || vm.Selected is not { } c || MacModelPicker.SelectedItem is not MacModel.Choice choice) return;
        if (choice == shownMacModel) { vm.Message = Text.Get($"此虚拟机已经是 {choice.Name}。", $"The Mac model already is {choice.Name}.", $"Mac の機種はすでに {choice.Name} です。"); return; }
        if (!ConfirmDialog.Ask(this, Text.Get("更换 Mac 机型", "Change the Mac model", "Mac の機種を変更"), Text.Get($"把此虚拟机改为 {choice.Name}？\n\n· macOS 会把它当作另一台 Mac：序列号会换，iCloud、iMessage 和 App Store 会把它当作新设备，可能要重新登录。\n· 如果 macOS 里登录了 Apple 账户，更稳妥的做法是先在 macOS 里退出登录，换好机型后再登录。\n· 磁盘、系统 UUID 和网卡地址不变。\n· 以后切回原来的机型，会用回它原来的序列号。\n· 现在的引导镜像留作备份（OpenCore.img.previous）。",
                $"Change this VM's Mac model to {choice.Name}?\n\n· macOS takes it for another Mac: the serial number changes, so iCloud, iMessage and the App Store see a new device and may ask you to sign in again.\n· If macOS is signed in to an Apple Account, the safer order is to sign out in macOS first and sign in again after the change.\n· The disk, the system UUID and the network address stay.\n· Going back to the earlier model brings back the serial number it had.\n· The present boot image is kept as a backup (OpenCore.img.previous).",
                $"この VM の Mac の機種を {choice.Name} に変更しますか？\n\n· macOS はこの VM を別の Mac とみなします。シリアル番号が変わるため、iCloud、iMessage、App Store には新しいデバイスとして見え、サインインし直すよう求められることがあります。\n· macOS で Apple アカウントにサインインしている場合は、先に macOS でサインアウトし、変更後にもう一度サインインするほうが安全です。\n· ディスク、システム UUID、ネットワークアドレスは変わりません。\n· 元の機種に戻すと、以前のシリアル番号に戻ります。\n· 現在の起動イメージはバックアップとして保持されます（OpenCore.img.previous）。"),
                Text.Get("更换机型", "Change model", "機種を変更"), Text.Get("取消", "Cancel", "キャンセル"), ConfirmDialog.Kind.Question)) { await ShowMacModel(); return; }
        await Work(async () =>
        {
            await VmService.RequireStopped(c);
            bool changed = await MacModel.Switch(c, vm.Engine, choice.Id, vm.DataDirectory, new Progress<string>(s => vm.Message = s), CancellationToken.None);
            vm.Message = changed ? Text.Get($"已改为 {choice.Name}，下次启动生效。", $"The Mac model is now {choice.Name}. It applies at the next start.", $"Mac の機種を {choice.Name} に変更しました。次回の起動時に適用されます。") : Text.Get($"此虚拟机已经是 {choice.Name}。", $"The Mac model already is {choice.Name}.", $"Mac の機種はすでに {choice.Name} です。");
        });
        await ShowMacModel();
    }
    void CloseWindow(object sender, RoutedEventArgs e) => Close();
    void MinimizeWindow(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void MaximizeWindow(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    async void MachineChanged(object sender, SelectionChangedEventArgs e) { if (!IsLoaded) return; if (!vm.Busy) await vm.Refresh(); await ShowMacModel(); }
    async void RefreshState(object sender, RoutedEventArgs e) => await Work(async () => { await vm.ReloadArm(); UpdateCapability(); await vm.Refresh(); vm.Message = vm.Status; });
    async void ImportVm(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = Text.Get("选择新通道虚拟机的 state/config.json", "Select the VM state/config.json for the new graphics path", "新しいグラフィックス経路の VM の state/config.json を選択"), Filter = Text.Get("虚拟机配置|config.json|JSON 配置|*.json", "VM configuration|config.json|JSON configuration|*.json", "VM の構成|config.json|JSON 構成|*.json") };
        if (dialog.ShowDialog(this) == true) await Work(() => { vm.Add(dialog.FileName); vm.Message = Text.Get("已导入配置。原磁盘继续使用，未复制或修改。", "Configuration imported. The original disk is used without copying or modifying it.", "構成をインポートしました。元のディスクは、コピーも変更もせずにそのまま使います。"); return Task.CompletedTask; });
    }
    async void SaveVm(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        EnsureValidFields(); var c = Current(); await VmService.RequireStopped(c);
        if (c.FreePointer && !vm.Engine.SupportsFreePointer) throw new InvalidOperationException(Text.Get("当前运行组件不支持自由鼠标。", "This runtime does not support free pointer.", "このランタイムはフリーポインターに対応していません。"));
        if (c.IsArm64) await vm.Arm.Save(c); else c.Save();
        vm.Message = Text.Get("配置已保存，下次启动生效。", "Settings saved. Changes apply at the next start.", "設定を保存しました。変更は次回の起動時に適用されます。");
    });
    async void StartVm(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        EnsureValidFields(); vm.Message = Text.Get("正在检查并启动虚拟机…", "Checking and starting the VM…", "VM を確認して起動しています…");
        await VmService.RequireStopped(Current());
        Current().Validate();
        // A runtime this Manager's command line does not fit is replaced first, with the user's say.
        bool replace = EnvironmentSetup.RuntimeUpdateRequired(vm.Engine, vm.DataDirectory) || await EnvironmentSetup.RuntimeIncompatible(vm.Engine, CancellationToken.None);
        if (replace && !ConfirmDialog.Ask(this, Text.Get("需要更新运行组件", "The runtime must be updated", "ランタイムのアップデートが必要です"), EnvironmentSetup.RuntimeUpdateRequiredText() + Text.Get("\n\n现在下载并更新吗？更新后虚拟机会接着启动。虚拟机和磁盘不受影响。", "\n\nDownload and update it now? The VM starts afterwards. VMs and disks are not affected.", "\n\n今すぐダウンロードしてアップデートしますか？アップデート後に VM が起動します。VM とディスクには影響しません。"),
                Text.Get("下载并更新", "Download and update", "ダウンロードしてアップデート"), Text.Get("取消", "Cancel", "キャンセル"), ConfirmDialog.Kind.Question))
        {
            vm.Message = Text.Get("运行组件没有更新，虚拟机未启动。", "The runtime was not updated. The VM was not started.", "ランタイムはアップデートされませんでした。VM は起動していません。"); return;
        }
        try { await EnsureRuntime(replace); }
        catch (OperationCanceledException) { vm.Message = Text.Get("已取消环境准备，虚拟机未启动。", "Setup cancelled. The VM was not started.", "セットアップをキャンセルしました。VM は起動していません。"); return; }
        if (replace) { try { await DetectEnvironment(); } catch (OperationCanceledException) { } }
        if (Current().IsArm64)
        {
            var target = Current();
            if (!ConfirmDialog.Ask(this, (string)FindResource("S24"),
                $"{target.Name}\n{target.DirectoryPath}\n\n{FindResource("ArmStarting")}",
                (string)FindResource("S24"), (string)FindResource("S75"), ConfirmDialog.Kind.Question)) return;
            var started = await vm.Arm.Start(target);
            vm.Message = (string)FindResource(started.Accelerator == "tcg" ? "ArmFallback" : "ArmStarted") + " " + target.Name;
            return;
        }
        await BootImage.EnsureCurrent(Current(), vm.Engine, vm.DataDirectory, new Progress<string>(s => vm.Message = s), CancellationToken.None);
        string key = LaunchPlan.ResolveOsk(Environment.GetEnvironmentVariable("WEIMS_OSK"));
        var run = await VmService.Start(Current(), vm.Engine, key, Path.Combine(AppContext.BaseDirectory, "launch-vm.ps1"));
        vm.Message = Text.Get("已启动独立显示窗口。日志：", "Separate display started. Logs: ", "独立した表示ウィンドウを起動しました。ログ：") + run;
    });
    async void ShutdownVm(object sender, RoutedEventArgs e) => await Work(async () => { await VmService.Shutdown(Current()); vm.Message = Text.Get("已请求 macOS 关机。有未保存的文档时 macOS 会先询问；关机完成后虚拟机窗口自动关闭。", "Asked macOS to shut down. It asks about unsaved documents first; the VM window closes when it has powered off.", "macOS にシステム終了を要求しました。保存されていない書類がある場合は先に確認されます。電源が切れると VM のウィンドウは閉じます。"); });
    /// <summary>The question Shut down now asks first, in the Manager's language.</summary>
    public static (string Heading, string Body, string Confirm, string Cancel) ShutdownNowQuestion => (
        Text.Get("让 macOS 立即关机？", "Shut macOS down now?", "macOS を今すぐシステム終了しますか？"),
        Text.Get("所有应用会直接退出，不会询问是否保存文档，未保存的内容会丢失。磁盘照常卸载，不会损坏。\n只在“正常关机”没有反应时使用，例如 macOS 停在设置助理时。",
            "Every app quits at once without asking to save documents, so unsaved work is lost. The disks are unmounted as at any shutdown.\nUse it only where Shut down gets no answer, as in Setup Assistant.",
            "すべてのアプリが書類の保存を確認せずにすぐに終了するため、保存されていない作業は失われます。ディスクは通常のシステム終了と同じようにアンマウントされます。\n「システム終了」に応答がないとき（設定アシスタントの画面など）にだけ使ってください。"),
        Text.Get("立即关机", "Shut down now", "今すぐシステム終了"), Text.Get("取消", "Cancel", "キャンセル"));
    async void ShutdownVmNow(object sender, RoutedEventArgs e)
    {
        if (vm.Busy) return;
        if (!ConfirmDialog.Ask(this, ShutdownNowQuestion.Heading, ShutdownNowQuestion.Body, ShutdownNowQuestion.Confirm, ShutdownNowQuestion.Cancel)) return;
        await Work(async () => { await VmService.ShutdownNow(Current()); vm.Message = Text.Get("已请求 macOS 立即关机；关机完成后虚拟机窗口自动关闭。若 macOS 没有关机：更新运行组件后的第一次启动里这项还不起作用，请改用“正常关机”。", "Asked macOS to shut down now. The VM window closes when it has powered off. If macOS does not shut down: in the first start after a runtime update this does not work yet; use Shut down instead.", "macOS に今すぐシステム終了するよう要求しました。電源が切れると VM のウィンドウは閉じます。macOS がシステム終了しない場合：ランタイムのアップデート後の最初の起動では、この機能はまだ使えません。代わりに「システム終了」を使ってください。"); });
    }
    async void ToggleFullScreen(object sender, RoutedEventArgs e) => await Work(() =>
    {
        VmService.ToggleFullScreen(Current());
        vm.Message = Text.Get("已切换虚拟机窗口的全屏状态。在虚拟机窗口里按 Ctrl+Alt+Enter 也可以切换；全屏时把鼠标停在屏幕顶部中间，会出现带“最小化”和“返回窗口”的小工具条。", "Asked the VM window to enter or leave full screen. Ctrl+Alt+Enter in the VM window does the same; in full screen, rest the pointer at the top centre of the screen for a small bar with Minimize and Back to window.", "VM のウィンドウに全画面表示の切り替えを要求しました。VM のウィンドウで Ctrl+Alt+Enter を押しても同じです。全画面表示中は、ポインターを画面上端の中央に置くと、「最小化」と「ウィンドウに戻る」のある小さなバーが表示されます。");
        return Task.CompletedTask;
    });
    async void ForceStop(object sender, RoutedEventArgs e)
    {
        if (vm.Busy) return;
        if (!ConfirmDialog.Ask(this, Text.Get("确认强制停止", "Confirm force stop", "強制停止の確認"), Text.Get("立即停止当前虚拟机的 QEMU 进程？尚未保存的数据可能丢失。", "Stop this VM's QEMU process immediately? Unsaved data may be lost.", "この VM の QEMU プロセスをすぐに停止しますか？保存されていないデータが失われる可能性があります。"),
                Text.Get("强制停止", "Force stop", "強制停止"), Text.Get("取消", "Cancel", "キャンセル"))) return;
        await Work(async () => { await VmService.Power(Current(), "quit"); vm.Message = Text.Get("已请求 QEMU 退出。", "QEMU exit requested.", "QEMU の終了を要求しました。"); });
    }
    void ChooseEngine(object sender, RoutedEventArgs e)
    {
        string tag = (string)((Button)sender).Tag;
        if (tag == "qemu") { var d = new OpenFileDialog { Filter = "QEMU|qemu-system-x86_64.exe" }; if (d.ShowDialog(this) == true) vm.Engine.Qemu = d.FileName; }
        else { var d = new OpenFolderDialog(); if (d.ShowDialog(this) == true) { if (tag == "runtime") vm.Engine.RuntimeBin = d.FolderName; else vm.Engine.Bios = d.FolderName; } }
        UpdateCapability();
    }
    async void SaveEngine(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        vm.Engine.Validate(); using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var env = new Dictionary<string,string> { ["PATH"] = vm.Engine.RuntimeBin + ";" + Environment.GetEnvironmentVariable("PATH") };
        var version = await ProcessRunner.Run(vm.Engine.Qemu, new[] { "--version" }, env, limit.Token);
        var device = await ProcessRunner.Run(vm.Engine.Qemu, new[] { "-device", "reims-graphics-pci,help" }, env, limit.Token);
        if (device.Contains("guest-memory")) throw new InvalidOperationException(Text.Get("此 QEMU 属于 1.2 及更早版本，与当前版本不兼容。", "This QEMU belongs to version 1.2 or earlier and does not work with this version.", "この QEMU はバージョン 1.2 以前のもので、このバージョンでは動作しません。"));
        var accel = await ProcessRunner.Run(vm.Engine.Qemu, new[] { "-accel", "help" }, env, limit.Token);
        if (!accel.Contains("whpx")) throw new InvalidOperationException(Text.Get("此 QEMU 未编译 WHPX。", "This QEMU was built without WHPX.", "この QEMU は WHPX なしでビルドされています。"));
        await ProcessRunner.Run(vm.Engine.PowerShell, new[] { "-NoProfile", "-Command", "$PSVersionTable.PSVersion.Major" }, null, limit.Token);
        vm.SaveEngine(); UpdateCapability(); vm.Message = Text.Get("运行组件检查通过并已保存。WHPX 启用状态和 Vulkan 设备将在实际启动时确认。", "Runtime components checked and saved. WHPX and Vulkan availability will be confirmed at startup.", "ランタイムのコンポーネントを確認して保存しました。WHPX と Vulkan が使えるかどうかは起動時に確認されます。"); vm.Details = version + "\n" + device;
    });
    async void Preview(object sender, RoutedEventArgs e) => await Work(() =>
    {
        EnsureValidFields(); var c = Current();
        var plan = LaunchPlan.Build(c, vm.Engine, Path.Combine(c.DirectoryPath, "logs", "preview"), new string('x', 64), "weims-preview");
        vm.Details = plan.Preview + "\n\n" + string.Join("\n", plan.Environment.Where(v => v.Key != "PATH").Select(v => v.Key + "=" + v.Value)); vm.Message = Text.Get("参数预览完成；未启动虚拟机，未写入配置。", "Arguments previewed. No VM started or configuration written.", "引数をプレビューしました。VM は起動しておらず、構成も書き込んでいません。"); return Task.CompletedTask;
    });
    string LogDirectory()
    {
        var c = Current(); var rt = VmService.Runtime(c);
        return rt?["run_directory"]?.GetValue<string>() ?? Path.Combine(c.DirectoryPath, "logs");
    }
    async void ReadLogs(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        var current = Current();
        var dir = LogDirectory();
        var summary = current.IsArm64 ? await vm.Arm.RuntimeSummary(current) : "";
        if (!Directory.Exists(dir) && !current.IsArm64) throw new DirectoryNotFoundException(Text.Get("尚无运行日志。", "No runtime logs yet.", "実行ログはまだありません。"));
        var files = current.IsArm64 ? new[] { "qemu.log" } : new[] { "stderr.log", "stdout.log", "serial.log" };
        var tail = await Task.Run(() => string.Join("\n", files.Where(n => File.Exists(Path.Combine(dir,n))).Select(n => n + "\n" + ReadTail(Path.Combine(dir,n)))));
        var recent = await Task.Run(() => VmDiagnostics.Recent(dir, current.IsArm64));
        var resets = await Task.Run(() => DisplayResets.Recent(VmDiagnostics.LogPath(dir, current.IsArm64)));
        vm.Details = string.Join("\n\n", new[] { summary, recent, resets, tail }.Where(s => s.Length != 0));
        vm.Message = Text.Get("已读取最近日志尾部；启动密钥不出现在参数预览中。", "Recent log tails loaded. Startup keys are hidden in argument previews.", "最近のログの末尾を読み込みました。引数のプレビューでは起動キーを表示しません。");
    });
    static string ReadTail(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        f.Seek(Math.Max(0, f.Length - 32000), SeekOrigin.Begin); using var r = new StreamReader(f);
        // Never include device identifiers, installer tickets or machine identity in the diagnostics pane.
        return string.Join("\n", r.ReadToEnd().Split('\n').Where(s => !System.Text.RegularExpressions.Regex.IsMatch(s,
            @"(?i)serial|udid|uuid|ecid|iobridge|os[kK]=|ticket|token|password|fingerprint|private.key|(?:[a-f0-9]{2}[:-]){5}[a-f0-9]{2}")));
    }
    async void OpenLogs(object sender, RoutedEventArgs e) => await Work(() => { var dir = LogDirectory(); if (!Directory.Exists(dir)) throw new DirectoryNotFoundException(Text.Get("尚无运行日志。", "No runtime logs yet.", "実行ログはまだありません。")); Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { dir }, UseShellExecute = false }); return Task.CompletedTask; });
    // ---- Guest Tools ----
    async void ToggleIntegration(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        var c = Current(); bool on = ((CheckBox)sender).IsChecked == true;
        c.IntegrationEnabled = on;
        try { c.SaveOnly("integration_enabled"); } catch { c.IntegrationEnabled = !on; throw; }
        // Turning it off ends the broker of a running VM. Turning it on needs nothing here: the refresh that follows starts one.
        if (!on) { try { await Integration.Command(c, "stop"); } catch (IOException) { } }
        vm.Message = on ? Text.Get("已开启 Guest Tools 集成。", "Guest Tools integration is on.", "Guest Tools との連携がオンになりました。") : Text.Get("已关闭 Guest Tools 集成。", "Guest Tools integration is off.", "Guest Tools との連携がオフになりました。");
    });
    async void ToggleClipboard(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        var c = Current(); string before = c.ClipboardMode;
        c.ClipboardMode = ((CheckBox)sender).IsChecked == true ? "text" : "off";
        try { c.SaveOnly("clipboard_mode"); } catch { c.ClipboardMode = before; throw; } finally { vm.ClipboardChanged(); }
        // A running broker reads the new mode at once; without one there is nothing to tell.
        try { await Integration.Command(c, "reload"); } catch (IOException) { }
        vm.Message = c.ClipboardMode == "text" ? Text.Get("剪贴板文本共享已开启。", "Clipboard text sharing is on.", "クリップボードのテキスト共有がオンになりました。") : Text.Get("剪贴板共享已关闭。", "Clipboard sharing is off.", "クリップボードの共有がオフになりました。");
    });
    async void ToggleClipboardFiles(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        bool on = ((CheckBox)sender).IsChecked == true;
        try { await Integration.ApplyClipboardFiles(Current(), on); } finally { vm.ClipboardChanged(); }
        vm.Message = on ? Text.Get("文件复制粘贴已开启。", "Copy and paste of files is on.", "ファイルのコピーと貼り付けがオンになりました。") : Text.Get("文件复制粘贴已关闭。", "Copy and paste of files is off.", "ファイルのコピーと貼り付けがオフになりました。");
    });
    // Shared folders and the upload limit are stored and taken up at once, like the clipboard setting.
    Task StoreShares(IReadOnlyList<ShareConfig> shares, int uploadLimitMiB, string done) => Work(async () =>
    {
        try { await Integration.ApplyShares(Current(), shares, uploadLimitMiB); } finally { vm.SharesChanged(); }
        vm.Message = done;
    });
    async void AddShare(object sender, RoutedEventArgs e)
    {
        if (vm.Busy || vm.Selected is not { } c) return;
        var dialog = new OpenFolderDialog { Title = Text.Get("选择要与 macOS 共享的文件夹", "Choose a folder to share with macOS", "macOS と共有するフォルダーを選択") };
        if (dialog.ShowDialog(this) != true) return;
        var shares = c.Shares.ToList();
        if (shares.Any(s => s.Path.Equals(dialog.FolderName, StringComparison.OrdinalIgnoreCase))) { vm.Message = Text.Get("这个文件夹已经共享了。", "That folder is shared already.", "このフォルダーはすでに共有されています。"); return; }
        shares.Add(new ShareConfig(ShareConfig.SuggestName(dialog.FolderName, shares.Select(s => s.Name)), dialog.FolderName, false));
        await StoreShares(shares, c.UploadLimitMiB, Text.Get("已共享文件夹。稍后它会出现在 macOS 个人文件夹下的 Weims Shared Folders 里。", "Folder shared. In a moment it appears in Weims Shared Folders in the macOS home folder.", "フォルダーを共有しました。まもなく macOS のホームフォルダー内の Weims Shared Folders に表示されます。"));
    }
    async void RemoveShare(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ShareRow row || vm.Selected is not { } c) return;
        await StoreShares([.. c.Shares.Where(s => s != row.Share)], c.UploadLimitMiB, Text.Get("已停止共享这个文件夹。", "That folder is no longer shared.", "このフォルダーの共有を停止しました。"));
    }
    async void ToggleShareReadOnly(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ShareRow row || vm.Selected is not { } c) return;
        bool readOnly = ((CheckBox)sender).IsChecked == true;
        await StoreShares([.. c.Shares.Select(s => s == row.Share ? s with { ReadOnly = readOnly } : s)], c.UploadLimitMiB,
            readOnly ? Text.Get("macOS 现在只能读这个文件夹。", "macOS can now only read that folder.", "macOS はこのフォルダーを読み取ることしかできなくなりました。") : Text.Get("macOS 现在可以读写这个文件夹。", "macOS can now read and write that folder.", "macOS はこのフォルダーの読み書きができるようになりました。"));
    }
    async void ApplyUploadLimit(object sender, RoutedEventArgs e)
    {
        if (vm.Selected is not { } c) return;
        if (!int.TryParse(vm.UploadLimitText.Trim(), out int mib)) { vm.Message = Text.Get("上传限速应为整数，单位是 MiB/s；0 表示不限。", "The upload limit is a whole number of MiB/s; 0 means no limit.", "アップロード上限は MiB/s 単位の整数で指定してください。0 は無制限です。"); return; }
        await StoreShares(c.Shares, mib, mib == 0 ? Text.Get("已取消上传限速。", "Uploads from macOS are no longer limited.", "macOS からのアップロードの上限を解除しました。") : Text.Get($"上传限速已设为 {mib} MiB/s。", $"Uploads from macOS are limited to {mib} MiB/s.", $"macOS からのアップロードを {mib} MiB/s に制限しました。"));
    }
    // Plugs the install disk, carrying this VM's pairing ticket, into the running VM. See InstallMedia.
    async void InstallGuestTools(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        await InstallMedia.Insert(Current());
        vm.Message = Text.Get("安装盘已插入虚拟机。请在 macOS 里打开“Weims Guest Tools”并双击安装器。", "The install disk is in the VM. In macOS, open \"Weims Guest Tools\" and double-click the installer.", "インストールディスクが VM に挿入されています。macOS で「Weims Guest Tools」を開き、インストーラーをダブルクリックしてください。");
    });
    // Pairing compares a number shown on both sides; nothing is typed. See PairingSession in the broker.
    async void PairGuestTools(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        await Integration.Command(Current(), "pair-begin");
        vm.Message = Text.Get("已打开配对，10 分钟内有效。请到 macOS 里发起配对。", "Pairing is open for 10 minutes. Start it in macOS.", "ペアリングを 10 分間受け付けます。macOS 側でペアリングを開始してください。");
    });
    Task AnswerPairing(bool same) => Work(async () =>
    {
        // The digits go along so that the answer can only apply to the number that was on screen.
        await Integration.Command(Current(), new System.Text.Json.Nodes.JsonObject { ["command"] = same ? "pair-confirm" : "pair-decline", ["digits"] = vm.PairingDigits });
        vm.Message = same ? Text.Get("配对完成。", "Paired.", "ペアリングしました。") : Text.Get("已拒绝这次配对请求，没有配对任何设备。", "That request was declined. Nothing was paired.", "この要求を拒否しました。何もペアリングされていません。");
    });
    async void ConfirmPairing(object sender, RoutedEventArgs e) => await AnswerPairing(true);
    async void DeclinePairing(object sender, RoutedEventArgs e) => await AnswerPairing(false);
    async void CancelPairing(object sender, RoutedEventArgs e) => await Work(async () => { await Integration.Command(Current(), "pair-cancel"); vm.Message = Text.Get("已取消配对。", "Pairing cancelled.", "ペアリングをキャンセルしました。"); });
    async void ResetPairing(object sender, RoutedEventArgs e)
    {
        if (vm.Busy) return;
        if (!ConfirmDialog.Ask(this, Text.Get("确认重置配对", "Confirm pairing reset", "ペアリングのリセットの確認"), Text.Get("重置后，这台虚拟机里所有已配对的 Guest Tools 都要重新配对。继续？", "After a reset every paired Guest Tools helper in this VM has to pair again. Continue?", "リセットすると、この VM 内のペアリング済みの Guest Tools ヘルパーはすべて、もう一度ペアリングする必要があります。続けますか？"),
                Text.Get("重置配对", "Reset pairing", "ペアリングをリセット"), Text.Get("取消", "Cancel", "キャンセル"))) return;
        await Work(async () => { await Integration.Command(Current(), "pair-reset"); vm.Message = Text.Get("配对已重置。", "Pairing reset.", "ペアリングをリセットしました。"); });
    }
    async void OpenArm64(object sender, RoutedEventArgs e)
    {
        if (vm.Busy) return;
        if (!File.Exists(Path.Combine(vm.Engine.RuntimeBin, "reims-ctl.exe"))
            || !File.Exists(Path.Combine(vm.Engine.RuntimeBin, "qemu-system-aarch64.exe")))
        {
            vm.Page = 5;
            vm.Message = (string)FindResource("ArmMissing");
            return;
        }
        var wizard = new Arm64Window(vm.Engine.RuntimeBin, vm.DataDirectory) { Owner = this };
        wizard.ShowDialog();
        await Work(() => vm.ReloadArm(wizard.SelectedName));
    }
    void NewVm(object sender, RoutedEventArgs e)
    {
        if (vm.Busy) return;
        var wizard = new RecoveryWindow(vm.Engine, vm.Repo, vm.DataDirectory) { Owner = this };
        if (wizard.ShowDialog() == true && wizard.Created != null) { vm.Add(wizard.Created.ConfigPath); vm.Page = 0; vm.Message = Text.Get("新虚拟机已准备好。请检查配置后启动恢复安装。", "The new VM is ready. Check its settings, then start recovery installation.", "新しい VM の準備ができました。設定を確認してから、復元からのインストールを開始してください。"); }
    }
}
