// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Weims.Core;

namespace Weims.Manager;

/// <summary>One of this PC's USB devices on the USB page: what it is, what it is doing, how it is given, and the one action it offers.</summary>
public sealed class UsbRow : Observable
{
    string state = "", action = "";
    bool canAct, given, givenAsDisk;
    int modeIndex;
    public UsbRow(HostUsbDevice device) { Device = device; }
    public HostUsbDevice Device { get; private set; }
    public string Name => Device.Name;
    public string Detail => $"{Device.Kind} · {Device.Ids} · {UsbSessions.ShortId(Device)}";
    /// <summary>The session's state, or why the device is not offered.</summary>
    public string State { get => state; set => Set(ref state, value); }
    public string Action { get => action; set => Set(ref action, value); }
    public bool CanAct { get => canAct; set => Set(ref canAct, value); }
    /// <summary>The selected VM has the device (or is getting it): the action takes it back.</summary>
    public bool Given { get => given; set => Set(ref given, value); }
    public int? Port { get; set; }
    /// <summary>The selected VM has the device's disk, not the device: giving it back asks to eject it in macOS first.</summary>
    public bool GivenAsDisk { get => givenAsDisk; set => Set(ref givenAsDisk, value); }
    public void Update(HostUsbDevice device) { Device = device; Changed(nameof(Name)); Changed(nameof(Detail)); Changed(nameof(ModeVisibility)); }

    /// <summary>A storage device that can be given either way, while it is not given, lets the user choose; a disk is the default.</summary>
    public bool UsbOnly { get; set; }
    public bool ChoosesMode => !UsbOnly && Device.CanBeDisk && Device.CanBeUsb && !Given;
    public Visibility ModeVisibility => ChoosesMode ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>0: as a disk; 1: as a USB device.</summary>
    public int ModeIndex { get => modeIndex; set => Set(ref modeIndex, value); }
    /// <summary>How the device is given when the user gives it.</summary>
    public string Mode => UsbOnly ? UsbSessionState.ModeUsb : ChoosesMode ? (ModeIndex == 1 ? UsbSessionState.ModeUsb : UsbSessionState.ModeDisk) : Device.DefaultMode;
    internal void GivenChanged() { Changed(nameof(ChoosesMode)); Changed(nameof(ModeVisibility)); }
}

public partial class MainWindow
{
    /// <summary>The navigation index of the USB page.</summary>
    public const int UsbPage = 3;
    public ObservableCollection<UsbRow> UsbRows { get; } = [];
    readonly DispatcherTimer usbTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    bool usbReading;

    /// <summary>
    /// Looks at the devices and the selected VM's sessions every two seconds while the USB page shows, and at once
    /// when it opens or the VM changes. Like the other things that run by themselves, left out where the caller says
    /// so (the interface's tests show devices of their own).
    /// </summary>
    void StartUsb(bool run)
    {
        if (!run) return;
        usbTimer.Tick += async (_, _) => await ReadUsb();
        // The model's changes may be told from another thread; the list is the window's, read and changed on its thread.
        vm.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(MainViewModel.Page) or nameof(MainViewModel.Selected) or nameof(MainViewModel.Running)) Dispatcher.InvokeAsync(ReadUsb); };
        usbTimer.Start();
        Closed += (_, _) => usbTimer.Stop();
    }

    async Task ReadUsb()
    {
        if (usbReading || vm.Page != UsbPage || WindowState == WindowState.Minimized || !IsVisible) return;
        usbReading = true;
        try
        {
            var c = vm.Selected;
            var (devices, sessions, repair) = await Task.Run(() => (UsbHost.List(), c == null ? [] : UsbSessions.Last(c), UsbSessions.RepairPending()));
            ShowUsb(devices, sessions, repair);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { UsbNote.Text = e.Message; }
        finally { usbReading = false; }
    }

    /// <summary>Shows the devices: each with the selected VM's session for it, or why it is not offered. Rows are kept where the device stays, so focus stays on them.</summary>
    public void ShowUsb(IReadOnlyList<HostUsbDevice> devices, IReadOnlyList<UsbSessionState> sessions, bool repair)
    {
        var now = DateTime.UtcNow;
        var offered = devices.Where(d => !d.IsHub).ToList();
        foreach (var gone in UsbRows.Where(r => offered.All(d => !d.InstanceId.Equals(r.Device.InstanceId, StringComparison.OrdinalIgnoreCase))).ToList()) UsbRows.Remove(gone);
        for (int i = 0; i < offered.Count; i++)
        {
            var d = offered[i];
            var row = UsbRows.FirstOrDefault(r => r.Device.InstanceId.Equals(d.InstanceId, StringComparison.OrdinalIgnoreCase));
            if (row == null) { row = new UsbRow(d); UsbRows.Insert(Math.Min(i, UsbRows.Count), row); } else row.Update(d);
            var session = sessions.FirstOrDefault(s => s.Device.Equals(d.InstanceId, StringComparison.OrdinalIgnoreCase));
            bool live = session?.Alive(now) == true;
            if (row.UsbOnly != (vm.Selected?.IsArm64 == true))
            {
                row.UsbOnly = vm.Selected?.IsArm64 == true;
                row.GivenChanged();
            }
            row.Port = live ? session!.Port : null;
            if (row.Given != live) { row.Given = live; row.GivenChanged(); }
            row.GivenAsDisk = live && session!.IsDisk;
            row.State = session != null && (live || now - session.Updated < TimeSpan.FromMinutes(5)) ? UsbSessions.Describe(session) : d.NotOffered ?? "";
            row.Action = live ? Text.Get("交回 Windows", "Give back to Windows", "Windows に戻す") : Text.Get("交给虚拟机", "Give to the VM", "VM に渡す");
            if (!live && row.UsbOnly && d.Offered && !d.CanBeUsb)
                row.State = Text.Get("仅 Intel 支持直接挂载磁盘。", "Direct disk attachment requires Intel.", "ディスクの直接接続は Intel のみです。");
            row.CanAct = live || (d.Offered && (!row.UsbOnly || d.CanBeUsb) && vm.Running && vm.Selected != null && !vm.Busy);
        }
        UsbRepair.Visibility = repair ? Visibility.Visible : Visibility.Collapsed;
        UsbNote.Text = vm.Running ? "" : Text.Get("虚拟机运行时才能把设备交给它。", "Devices can be given to the VM while it runs.", "デバイスは VM の実行中に渡せます。");
    }

    async void UsbAct(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not UsbRow row) return;
        var c = vm.Selected;
        if (c == null) return;
        try
        {
            if (row.Port is int port)
            {
                if (row.GivenAsDisk)
                {
                    var q = EjectFirstQuestion;
                    if (!ConfirmDialog.Ask(this, q.Heading, q.Body, q.Confirm, q.Cancel, ConfirmDialog.Kind.Question)) return;
                }
                UsbSessions.Detach(c, port);
                vm.Message = Text.Get("正在把设备交回 Windows…", "Giving the device back to Windows…", "デバイスを Windows に戻しています…");
            }
            else
            {
                if (!(await VmService.State(c)).Running) throw new InvalidOperationException(Text.Get("虚拟机没有在运行。", "The VM is not running.", "VM は実行されていません。"));
                UsbSessions.Attach(c, row.Device, row.Mode);
                vm.Message = Text.Get("请在 Windows 的管理员提示里确认，设备随后交给虚拟机。", "Confirm Windows' administrator prompt; the device then goes to the VM.", "Windows の管理者確認で許可すると、デバイスが VM に渡されます。");
            }
        }
        catch (Exception x) when (x is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            vm.Message = x.Message;
            ConfirmDialog.Tell(this, Text.Get("请检查", "Please check", "確認してください"), x.Message);
        }
        await ReadUsb();
    }

    /// <summary>Asked before a disk goes back to Windows: what macOS has not written yet would be lost, as with a stick pulled out.</summary>
    public static (string Heading, string Body, string Confirm, string Cancel) EjectFirstQuestion => (
        Text.Get("先在 macOS 里推出这块盘", "Eject the disk in macOS first", "先に macOS でディスクを取り出してください"),
        Text.Get("交回前请先在 macOS 里推出这块盘（访达侧栏里点推出按钮）。没推出就交回，就像直接拔掉 U 盘：macOS 还没写完的内容会丢失，盘上的文件系统可能需要修复。\n\n已经推出了吗？",
            "Before giving the disk back, eject it in macOS (the eject button beside it in Finder's sidebar). Giving it back without ejecting is like pulling out a stick: what macOS has not written yet is lost, and the disk's file system may need repair.\n\nHas it been ejected?",
            "Windows に戻す前に、macOS でディスクを取り出してください（Finder のサイドバーにある取り出しボタン）。取り出さずに戻すと、USB メモリーをそのまま抜いたのと同じで、macOS がまだ書き込んでいない内容は失われ、ディスクのファイルシステムの修復が必要になることがあります。\n\n取り出しましたか？"),
        Text.Get("已推出，交回", "Ejected: give it back", "取り出した。戻す"),
        Text.Get("取消", "Cancel", "キャンセル"));

    async void RepairUsb(object sender, RoutedEventArgs e)
    {
        try
        {
            bool ok = await Task.Run(UsbSessions.Repair);
            vm.Message = ok
                ? Text.Get("所有设备的 Windows 驱动都已还原。", "Windows' drivers are back for every device.", "すべてのデバイスで Windows のドライバーを戻しました。")
                : StillToRepair();
        }
        catch (System.ComponentModel.Win32Exception x) when (x.NativeErrorCode == 1223) { vm.Message = Text.Get("没有获得管理员许可，未修复。", "No administrator approval: nothing was repaired.", "管理者の許可がないため、修復しませんでした。"); }
        await ReadUsb();
    }
    /// <summary>
    /// What is still to be repaired and what to do for it. Windows enables a function only while the device is
    /// there, as Windows sees it: plugged in, and after macOS had it, plugged in again.
    /// </summary>
    public static string StillToRepair()
    {
        string names = string.Join(Text.Get("、", ", ", "、"), UsbSessions.PendingRepairs());
        return Text.Get($"还没还原：{names}。把它插在这台电脑上（iPhone、iPad 要解锁）；如果刚从虚拟机交回，先拔下再插回。然后再点“修复”。",
            $"Not put back yet: {names}. Plug it into this PC (unlock an iPhone or iPad); if it just came back from the VM, unplug it and plug it in again first. Then choose Repair again.",
            $"まだ戻っていません：{names}。この PC に接続してください（iPhone や iPad はロックを解除）。VM から戻したばかりなら、一度抜いて挿し直してください。そのあと、もう一度「修復」を選んでください。");
    }
}
