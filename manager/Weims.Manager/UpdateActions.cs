// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Weims.Core;

namespace Weims.Manager;

public partial class MainWindow
{
    public static string VersionNumber => typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    public string AppVersion => "Manager " + VersionNumber;
    ManagerRelease? update;
    string? downloadedUpdate;
    CancellationTokenSource? updateCancellation;
    string updateState = "idle";
    void RefreshUpdateText()
    {
        // What the chosen channel means for the version that is installed.
        bool previewBuild = ReleaseVersion.Parse(VersionNumber).Preview != null;
        UpdateChannel.Text = Channel == ReleaseChannel.Preview
            ? Text.Get("会收到更新的预览版和正式版。预览版以 Weims Manager Preview 的名字安装，与正式版并存，共用同一份设置。", "Newer preview and stable releases are offered. A preview installs as Weims Manager Preview beside the stable app and uses the same settings.", "新しいプレビューと正式リリースが提供されます。プレビューは Weims Manager Preview という名前で正式リリースのアプリと並べてインストールされ、同じ設定を使います。")
            : previewBuild
                ? Text.Get("只会收到正式版。现在装的是预览版，它会保留到出现比它新的正式版为止。", "Only stable releases are offered. The installed preview stays until a stable release newer than it exists.", "正式リリースのみが提供されます。インストール済みのプレビューは、それより新しい正式リリースが出るまでそのまま残ります。")
                : Text.Get("只会收到正式版。", "Only stable releases are offered.", "正式リリースのみが提供されます。");
        UpdateStatus.Text = updateState switch
        {
            "checking" => Text.Get("正在检查 GitHub 发布…", "Checking GitHub releases…", "GitHub のリリースを確認しています…"),
            "current" => Text.Get("当前没有更新的兼容版本。", "No newer compatible release is available.", "互換性のある新しいリリースはありません。"),
            "available" => Text.Get("可用更新：", "Update available: ", "利用可能なアップデート：") + update?.Tag,
            "downloading" => Text.Get("正在下载并校验更新…", "Downloading and verifying update…", "アップデートをダウンロードして検証しています…"),
            "ready" => Text.Get("更新已下载并校验。关闭所有 QEMU 虚拟机和其他管理器窗口后，点击一键更新继续安装。", "Update downloaded and verified. Close all QEMU VMs and other Manager windows, then click Update now to install.", "アップデートをダウンロードして検証しました。すべての QEMU VM とほかのマネージャーのウィンドウを閉じてから、「今すぐアップデート」をクリックしてインストールしてください。"),
            "cancelled" => Text.Get("已取消，可以重试。", "Cancelled. You can retry.", "キャンセルしました。再試行できます。"),
            "failed" => Text.Get("更新未完成，请检查下方错误后重试。", "Update incomplete. Review the error below and retry.", "アップデートが完了していません。下のエラーを確認して再試行してください。"),
            _ => Text.Get("点击检查更新以连接 GitHub。", "Click Check for updates to connect to GitHub.", "「アップデートを確認」をクリックすると GitHub に接続します。")
        };
        if (update == null) ReleaseNotes.SetResourceReference(System.Windows.Controls.TextBox.TextProperty, "UpdateCurrentNotes");
        else ReleaseNotes.Text = string.IsNullOrWhiteSpace(update.Notes) ? Text.Get("此版本未提供更新说明。", "No release notes were provided for this version.", "このバージョンにはリリースノートがありません。") : update.Notes;
        InstallUpdateButton.IsEnabled = update != null && !vm.Busy;
        FollowUpdateDot();
    }
    string Channel => ChannelPicker.SelectedValue as string ?? ReleaseChannel.Read(vm.DataDirectory, VersionNumber);
    bool changingChannel;
    void ChangeChannel(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!IsLoaded || changingChannel || ChannelPicker.SelectedValue is not string choice) return;
        changingChannel = true;
        try
        {
            ReleaseChannel.Write(vm.DataDirectory, choice);
            // What was found or downloaded belongs to the channel that was left.
            update = null; downloadedUpdate = null; updateState = "idle";
            vm.Message = Text.Get("更新频道已切换，点击检查更新。", "Update channel changed. Click Check for updates.", "アップデートチャネルを変更しました。「アップデートを確認」をクリックしてください。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ChannelPicker.SelectedValue = ReleaseChannel.Read(vm.DataDirectory, VersionNumber); vm.Message = ex.Message;
        }
        finally { changingChannel = false; }
        RefreshUpdateText();
    }
    async void CheckUpdates(object sender, RoutedEventArgs e)
    {
        await UpdateWork(async token =>
        {
            update = null; downloadedUpdate = null; ReleaseNotes.Text = "";
            updateState = "checking"; RefreshUpdateText(); UpdateProgress.IsIndeterminate = true;
            using var service = new ManagerUpdates(); update = await service.Check(VersionNumber, Channel == ReleaseChannel.Preview, token);
            updateState = update == null ? "current" : "available";
            ReleaseNotes.Text = update?.Notes ?? "";
        });
    }
    async Task UpdateWork(Func<CancellationToken, Task> action)
    {
        if (vm.Busy) return;
        await Work(async () =>
        {
            updateCancellation = new CancellationTokenSource(TimeSpan.FromMinutes(20));
            CancelUpdateButton.IsEnabled = true; InstallUpdateButton.IsEnabled = false;
            try { await action(updateCancellation.Token); }
            catch (OperationCanceledException) { updateState = "cancelled"; }
            catch { updateState = "failed"; throw; }
            finally { updateCancellation.Dispose(); updateCancellation = null; CancelUpdateButton.IsEnabled = false; UpdateProgress.IsIndeterminate = false; }
        });
        RefreshUpdateText();
    }
    async void InstallUpdate(object sender, RoutedEventArgs e)
    {
        if (update == null) return;
        await UpdateWork(async token =>
        {
            var release = update;
            if (downloadedUpdate == null)
            {
                updateState = "downloading"; RefreshUpdateText(); UpdateProgress.Value = 0;
                using var service = new ManagerUpdates();
                downloadedUpdate = await service.Download(release, Path.Combine(vm.DataDirectory, "updates"), new Progress<double>(p => UpdateProgress.Value = p), token);
            }
            updateState = "ready";
            if (!await ReadyToInstall()) return;
            await HandOver(release, downloadedUpdate, null, null, token);
        });
    }
    /// <summary>
    /// Whether Manager can be replaced now: no VM runs, registered or not (a guest is never stopped to update its
    /// manager), and no other Manager window is open.
    /// </summary>
    async Task<bool> ReadyToInstall()
    {
        foreach (var machine in vm.Machines) if (!(await VmService.State(machine)).CanEdit) return false;
        var processes = Process.GetProcessesByName("qemu-system-x86_64")
            .Concat(Process.GetProcessesByName("qemu-system-aarch64")).ToArray();
        bool any = processes.Length != 0; foreach (var process in processes) process.Dispose();
        if (any) return false;
        var managers = Process.GetProcessesByName("Weims.Manager");
        bool otherManager = managers.Any(p => p.Id != Environment.ProcessId);
        foreach (var process in managers) process.Dispose();
        return !otherManager;
    }
    /// <summary>
    /// Hands the verified installer to update-manager.ps1, which installs it once this Manager has exited and starts
    /// the installed one. <paramref name="remove"/> is an uninstaller the helper runs after a successful installation
    /// (the preview app, when going back from a preview to a stable release); <paramref name="channel"/> the update
    /// channel it then saves.
    /// </summary>
    async Task HandOver(ManagerRelease release, string installer, string? remove, string? channel, CancellationToken token)
    {
        await ManagerUpdates.Verify(installer, release.Sha256, token);
        string installDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", release.Version.Preview == null ? "Weims Manager" : "Weims Manager Preview");
        // Honor custom installation locations for this channel only.
        string appId = ManagerUpdates.AppId(release.Version);
        using var uninstall = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + appId);
        if (appId.Length != 0 && uninstall?.GetValue("InstallLocation") is string location && !string.IsNullOrWhiteSpace(location)) installDir = location;
        if (installDir.Contains('"')) throw new InvalidDataException("Invalid installation directory.");
        string job = Path.Combine(vm.DataDirectory, "updates", "install-" + Guid.NewGuid().ToString("N") + ".json");
        JsonFiles.Write(job, new { pid = Environment.ProcessId, started = Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks.ToString(), installer, sha256 = release.Sha256, destination = installDir, data = vm.DataDirectory, remove = remove ?? "", channel = channel ?? "" });
        // Copy the helper outside the installation directory before it is replaced.
        string helper = Path.ChangeExtension(job, ".ps1"); File.Copy(Path.Combine(AppContext.BaseDirectory, "update-manager.ps1"), helper);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", helper, "-JobFile", job }) start.ArgumentList.Add(arg);
        using var child = Process.Start(start) ?? throw new IOException("Could not start the update helper.");
        // A cancelled/failed handoff cannot leave an installer waiting for a later exit.
        try
        {
            for (int i = 0; i < 300 && !File.Exists(job + ".ready"); i++)
            {
                if (child.HasExited) throw new IOException(Text.Get("更新助手启动失败，请查看 updates 文件夹中的日志。", "Update helper failed. See the log in the updates folder.", "アップデートヘルパーの起動に失敗しました。updates フォルダー内のログを確認してください。"));
                await Task.Delay(100, token);
            }
            if (!File.Exists(job + ".ready")) throw new IOException("Update helper did not become ready. Manager remains open.");
            token.ThrowIfCancellationRequested();
            File.WriteAllText(job + ".commit", "install");
        }
        catch
        {
            if (!child.HasExited) { child.Kill(); await child.WaitForExitAsync(); }
            throw;
        }
        Application.Current.Shutdown();
    }
    void CancelUpdate(object sender, RoutedEventArgs e) => updateCancellation?.Cancel();

    // Installing an earlier version in place of this one.
    bool olderLoaded;
    List<ManagerRelease> olderReleases = [];
    async void ListOlder(object sender, RoutedEventArgs e)
    {
        await UpdateWork(async token =>
        {
            OlderStatus.Text = Text.Get("正在读取 GitHub 发布…", "Reading GitHub releases…", "GitHub のリリースを読み込んでいます…");
            UpdateProgress.IsIndeterminate = true;
            using var service = new ManagerUpdates();
            ShowOlder(await service.Older(VersionNumber, Channel == ReleaseChannel.Preview, token));
        });
    }
    /// <summary>Puts the releases older than this one in the picker, newest first.</summary>
    public void ShowOlder(List<ManagerRelease> releases)
    {
        olderLoaded = true;
        olderReleases = releases;
        OlderPicker.ItemsSource = releases.Select(r => r.Tag.TrimStart('v') + (r.Version.Preview != null ? Text.Get("（预览版）", " (preview)", "（プレビュー）") : "")).ToList();
        OlderPicker.SelectedIndex = releases.Count > 0 ? 0 : -1;
        OlderPicker.IsEnabled = InstallOlderButton.IsEnabled = releases.Count > 0;
        OlderStatus.Text = releases.Count > 0 ? "" : Text.Get("没有可以安装的更早版本。", "There is no earlier version to install.", "インストールできる以前のバージョンはありません。");
    }
    /// <summary>
    /// Installs the chosen earlier release after asking. Refused while a VM runs, another Manager is open or a USB
    /// session is unfinished: an earlier version may know nothing of USB and could not put a device's drivers back.
    /// Going from a preview to a stable release, the preview app is uninstalled afterwards and the stable channel kept.
    /// </summary>
    async void InstallOlder(object sender, RoutedEventArgs e)
    {
        if (OlderPicker.SelectedIndex < 0 || OlderPicker.SelectedIndex >= olderReleases.Count || vm.Busy) return;
        var release = olderReleases[OlderPicker.SelectedIndex];
        // An earlier version may know nothing of USB, so nothing of a device's drivers may be left to it.
        if (Process.GetProcessesByName("Weims.Usb").Length != 0)
        {
            ConfirmDialog.Tell(this, Text.Get("先交回 USB 设备", "Give back the USB devices first", "先に USB デバイスを戻してください"), Text.Get("有 USB 设备还交给着虚拟机。先在 USB 页把它交回 Windows，再安装更早的版本。", "A USB device is still given to a VM. Give it back to Windows on the USB page first, then install the earlier version.", "USB デバイスがまだ VM に渡されています。先に USB ページで Windows に戻してから、以前のバージョンをインストールしてください。"));
            return;
        }
        if (UsbSessions.RepairPending())
        {
            ConfirmDialog.Tell(this, Text.Get("先在 USB 页修复", "Repair on the USB page first", "先に USB ページで修復してください"), StillToRepair() + Text.Get("\n\n修复完成后，再安装更早的版本。", "\n\nOnce it is repaired, install the earlier version.", "\n\n修復が終わってから、以前のバージョンをインストールしてください。"));
            return;
        }
        string? remove = null;
        bool leavePreview = ReleaseVersion.Parse(VersionNumber).Preview != null && release.Version.Preview == null;
        if (leavePreview) remove = PreviewUninstaller() ?? throw new InvalidOperationException(Text.Get("找不到 Weims Manager Preview 的卸载程序。", "The uninstaller of Weims Manager Preview was not found.", "Weims Manager Preview のアンインストーラーが見つかりません。"));
        string version = release.Tag.TrimStart('v');
        string body = Text.Get($"安装 {version}，替换现在的 {VersionNumber}？\n\n· 虚拟机、磁盘和设置不变。\n· 较早的版本可能不认识较新版本加的设置，也没有之后加的功能。\n· 管理器会关闭，装好后重新打开。", $"Install {version} in place of {VersionNumber}?\n\n· VMs, disks and settings stay as they are.\n· An earlier version may not know settings added by later ones, and lacks what came after it.\n· Manager closes and opens again once it is installed.", $"{VersionNumber} の代わりに {version} をインストールしますか？\n\n· VM、ディスク、設定はそのままです。\n· 以前のバージョンは、後のバージョンで加わった設定を認識せず、その後の機能もありません。\n· マネージャーは閉じ、インストール後にもう一度開きます。")
            + (leavePreview ? Text.Get("\n· 装好后会卸载 Weims Manager Preview，更新频道改为正式版。", "\n· Weims Manager Preview is uninstalled afterwards, and the update channel becomes Stable.", "\n· インストール後に Weims Manager Preview をアンインストールし、アップデートチャネルを正式リリースにします。") : "");
        if (!ConfirmDialog.Ask(this, Text.Get("安装更早的版本", "Install an earlier version", "以前のバージョンをインストール"), body, Text.Get("安装", "Install", "インストール"), Text.Get("取消", "Cancel", "キャンセル"), ConfirmDialog.Kind.Question)) return;
        await UpdateWork(async token =>
        {
            if (!await ReadyToInstall()) throw new InvalidOperationException(Text.Get("请先关闭所有虚拟机和其他管理器窗口。", "Shut down all VMs and close other Manager windows first.", "先にすべての VM をシステム終了し、ほかのマネージャーのウィンドウを閉じてください。"));
            OlderStatus.Text = Text.Get("正在下载并校验…", "Downloading and verifying…", "ダウンロードして検証しています…"); UpdateProgress.Value = 0;
            using var service = new ManagerUpdates();
            string installer = await service.Download(release, Path.Combine(vm.DataDirectory, "updates"), new Progress<double>(p => UpdateProgress.Value = p), token);
            await HandOver(release, installer, remove, leavePreview ? ReleaseChannel.Stable : null, token);
        });
    }
    /// <summary>The uninstaller Inno Setup registered for the preview app, if it is in that app's folder.</summary>
    static string? PreviewUninstaller()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + ManagerUpdates.AppId(ReleaseVersion.Parse("0.0.0-preview")));
        if (key?.GetValue("UninstallString") is not string command || key.GetValue("InstallLocation") is not string location) return null;
        string path = command.Trim().Trim('"');
        if (path.Contains('"') || !File.Exists(path) || !Path.GetFileName(path).StartsWith("unins", StringComparison.OrdinalIgnoreCase) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        return string.Equals(Path.GetFullPath(Path.GetDirectoryName(path)!).TrimEnd('\\'), Path.GetFullPath(location).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    // The automatic check (AutomaticUpdateCheck): as the window opens and once a day while it stays open.
    readonly DispatcherTimer updateTimer = new() { Interval = AutomaticUpdateCheck.Interval };
    readonly CancellationTokenSource closing = new();
    bool automaticUpdateChecks, checkingQuietly;
    void FollowAutomaticChecks()
    {
        if (automaticUpdateChecks && AutomaticUpdateCheck.Enabled(vm.DataDirectory)) updateTimer.Start(); else updateTimer.Stop();
    }
    async void ToggleAutoUpdateCheck(object sender, RoutedEventArgs e)
    {
        bool on = AutoUpdateCheck.IsChecked == true;
        try { AutomaticUpdateCheck.SetEnabled(vm.DataDirectory, on); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AutoUpdateCheck.IsChecked = !on; vm.Message = ex.Message; return; }
        vm.Message = on ? Text.Get("已开启自动检查更新。", "Automatic update checks are on.", "「アップデートを自動的に確認」をオンにしました。") : Text.Get("已关闭自动检查更新。需要时在此页点击“检查更新”。", "Automatic update checks are off. Click Check for updates on this page when you want to.", "「アップデートを自動的に確認」をオフにしました。必要なときは、このページで「アップデートを確認」をクリックしてください。");
        FollowAutomaticChecks();
        if (on) await CheckUpdatesQuietly();
    }
    /// <summary>
    /// Looks for a newer release without taking the window's controls, and points it out the first time a version is
    /// found (<see cref="UpdateFound"/>). A check that fails says nothing: no network, GitHub's limits or a release without its
    /// digest are not the person's to deal with here, and the button on the Updates page reports them.
    /// </summary>
    async Task CheckUpdatesQuietly()
    {
        if (!automaticUpdateChecks || checkingQuietly || vm.Busy || !AutomaticUpdateCheck.Enabled(vm.DataDirectory) || updateState is "checking" or "downloading" or "ready") return;
        checkingQuietly = true;
        ManagerRelease? found;
        try
        {
            using var service = new ManagerUpdates();
            found = await service.Check(VersionNumber, Channel == ReleaseChannel.Preview, closing.Token);
        }
        catch (Exception) { return; }
        finally { checkingQuietly = false; }
        // Meanwhile the person may have checked, downloaded or closed the window.
        if (found == null || closing.IsCancellationRequested || vm.Busy || updateState is "checking" or "downloading" or "ready") return;
        UpdateFound(found);
    }
    /// <summary>
    /// What an automatic check found: the Updates page offers it, and while that version was never shown there, a red
    /// dot beside Software updates in the sidebar points to it. Opening the page takes the dot away for that version
    /// for good (AutomaticUpdateCheck.NoticeShown); a later version brings it back.
    /// </summary>
    public void UpdateFound(ManagerRelease found)
    {
        if (update?.Tag != found.Tag) { update = found; downloadedUpdate = null; updateState = "available"; RefreshUpdateText(); }
        dotRelease = AutomaticUpdateCheck.NoticeDue(vm.DataDirectory, found) ? found : null;
        FollowUpdateDot();
    }
    ManagerRelease? dotRelease;
    /// <summary>Shows the red dot while a version is still to be pointed out, and takes it away once the page shows it.</summary>
    void FollowUpdateDot()
    {
        if (dotRelease != null && (update?.Tag != dotRelease.Tag || updateState != "available")) dotRelease = null;
        if (dotRelease != null && vm.Page == UpdatesPage) { AutomaticUpdateCheck.NoticeShown(vm.DataDirectory, dotRelease); dotRelease = null; }
        UpdateDot.Visibility = dotRelease != null ? Visibility.Visible : Visibility.Collapsed;
    }
    public const int UpdatesPage = 7;
}
