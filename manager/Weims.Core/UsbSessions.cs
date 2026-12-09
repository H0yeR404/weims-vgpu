// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Weims.Core;

/// <summary>
/// One host USB device given to a running VM: a forwarder process (Weims.Usb.exe forward) per device, which
/// writes this state beside the VM's configuration every two seconds while it runs.
/// </summary>
/// <param name="State">One of the state constants below.</param>
/// <param name="Reason">For an ended or failed session, why, as one of the reason constants: the forwarder writes no text of its own, so the reader shows it in its language.</param>
/// <param name="Message">Detail in English for the log, from the helper or an exception.</param>
public sealed record UsbSessionState(int Port, string Device, string Ids, string Name, int Pid, string State, string Reason, string Message, DateTime Updated)
{
    /// <summary>Waiting for the user's answer to Windows' administrator prompt; preparing the device; waiting for it to be plugged in again; given to the guest; over; refused or failed.</summary>
    public const string Starting = "starting", Preparing = "preparing", Replug = "replug", Connected = "connected", Ended = "ended", Failed = "failed";
    /// <summary>The user detached it; the VM stopped; the device was unplugged; the administrator prompt was declined; the helper refused the device; another libusb-win32 is installed; the bundled driver is missing or wrong; Windows uses a disk on it; Windows' drivers were not all put back; the runtime has no usb-redir; anything else.</summary>
    public const string Detached = "detached", VmEnded = "vm", Unplugged = "unplugged", Declined = "declined", Refused = "refused", ForeignDriver = "foreign-driver",
        BadDriver = "bad-driver", DiskInUse = "disk-in-use", NotRestored = "not-restored", NoRedirection = "no-redirection", Error = "error";

    /// <summary>Whether the forwarder still runs: its state is recent and its process is there.</summary>
    public bool Alive(DateTime now)
    {
        if (State is Ended or Failed || now - Updated > TimeSpan.FromSeconds(10)) return false;
        try { using var p = Process.GetProcessById(Pid); return !p.HasExited; } catch (ArgumentException) { return false; }
    }
}

/// <summary>What the elevated helper says about its session (%ProgramData%\Weims\usb, which everyone may read and only administrators write).</summary>
public sealed record UsbHelperStatus(string State, string Message, DateTime Updated)
{
    public const string Preparing = "preparing", Replug = "replug", Ready = "ready", Restoring = "restoring", Done = "done", Failed = "failed";
}

public static class UsbSessions
{
    public const string ExecutableOverride = "WEIMS_USB_EXE";

    public static string Executable()
    {
        var custom = Environment.GetEnvironmentVariable(ExecutableOverride);
        return string.IsNullOrWhiteSpace(custom) ? Path.Combine(AppContext.BaseDirectory, "Weims.Usb.exe") : Path.GetFullPath(custom);
    }

    public static string StatePath(VmConfig c, int port) => Path.Combine(Integration.StateDirectory(c), $"usb-{port}.json");
    public static string StopPath(VmConfig c, int port) => Path.Combine(Integration.StateDirectory(c), $"usb-{port}.stop");

    // ---- the elevated helper's files ----

    public static string HelperFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Weims", "usb");
    /// <summary>A short name for a device in file names: its instance ID carries a serial number, which stays out of them.</summary>
    public static string HelperKey(string instanceId) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(instanceId.ToUpperInvariant())), 0, 8).ToLowerInvariant();
    public static string HelperStatusPath(string instanceId) => Path.Combine(HelperFolder, $"status-{HelperKey(instanceId)}.json");
    public static string HelperJournalPath(string instanceId) => Path.Combine(HelperFolder, $"session-{HelperKey(instanceId)}.json");

    public static UsbHelperStatus? HelperStatus(string instanceId) => ReadJson<UsbHelperStatus>(HelperStatusPath(instanceId));

    /// <summary>Whether a session ended without putting everything back (the helper was stopped, Windows shut down): an administrator's repair finishes it.</summary>
    /// <remarks>A journal whose helper still runs belongs to a session in progress, not to one that ended.</remarks>
    public static bool RepairPending()
    {
        try
        {
            return Directory.Exists(HelperFolder) && Directory.EnumerateFiles(HelperFolder, "session-*.json").Any(path => !HelperAlive(ReadJson<HelperJournalHead>(path)?.HelperPid ?? 0));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// The devices an ended session left for repair, by the names Windows gives them (the composite device's own
    /// name, or that of the function still disabled, such as "Apple iPad"), for the person to know what to plug in.
    /// </summary>
    public static IReadOnlyList<string> PendingRepairs()
    {
        try
        {
            if (!Directory.Exists(HelperFolder)) return [];
            return [.. Directory.EnumerateFiles(HelperFolder, "session-*.json").Select(ReadJson<HelperJournalHead>)
                .Where(j => j != null && !HelperAlive(j.HelperPid))
                .Select(j => DeviceName(j!.Children?.FirstOrDefault()) ?? DeviceName(j.Device) ?? Text.Get("一个 USB 设备", "a USB device", "USB デバイス"))
                .Distinct()];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    sealed record HelperJournalHead(int HelperPid, string? Device = null, List<string>? Children = null);

    /// <summary>A device's name from its registry entry, which every user may read: the friendly name, else the description.</summary>
    static string? DeviceName(string? instanceId)
    {
        if (string.IsNullOrEmpty(instanceId) || !OperatingSystem.IsWindows()) return null;
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + instanceId);
            var text = (key?.GetValue("FriendlyName") ?? key?.GetValue("DeviceDesc")) as string;
            // An entry such as "@oem12.inf,%apple.device%;Apple iPad" holds the shown text after its last semicolon.
            return string.IsNullOrWhiteSpace(text) ? null : text[(text.LastIndexOf(';') + 1)..].Trim();
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    static bool HelperAlive(int pid)
    {
        if (pid == 0) return false;
        try { using var p = Process.GetProcessById(pid); return !p.HasExited && p.ProcessName.Equals("Weims.Usb", StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    static T? ReadJson<T>(string path) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    // ---- sessions ----

    /// <summary>The VM's sessions whose forwarder still runs.</summary>
    public static IReadOnlyList<UsbSessionState> Active(VmConfig c)
    {
        var now = DateTime.UtcNow;
        return [.. Enumerable.Range(0, UsbPorts.Count).Select(p => ReadJson<UsbSessionState>(StatePath(c, p))).OfType<UsbSessionState>().Where(s => s.Alive(now))];
    }

    /// <summary>The VM's sessions, the last state of each port, ended ones too: what the user is shown.</summary>
    public static IReadOnlyList<UsbSessionState> Last(VmConfig c) => [.. Enumerable.Range(0, UsbPorts.Count).Select(p => ReadJson<UsbSessionState>(StatePath(c, p))).OfType<UsbSessionState>()];

    /// <summary>
    /// Gives the device to the running VM: starts its forwarder on a free guest port. The forwarder asks Windows for
    /// an administrator for its helper, so the user sees one prompt; it runs until <see cref="Detach"/>, the VM's
    /// end or the device's. Started through the shell, as the broker is, so that it inherits nothing from the caller.
    /// </summary>
    public static int Attach(VmConfig c, HostUsbDevice device)
    {
        if (device.Refusal is { } why) throw new InvalidOperationException(why);
        var active = Active(c);
        if (active.Any(s => string.Equals(s.Device, device.InstanceId, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(Text.Get("这个设备已经交给了这台虚拟机。", "This device is already given to this VM.", "このデバイスはすでにこの VM に渡されています。"));
        int port = Enumerable.Range(0, UsbPorts.Count).Where(p => active.All(s => s.Port != p)).DefaultIfEmpty(-1).First();
        if (port < 0) throw new InvalidOperationException(Text.Get($"一台虚拟机最多同时接 {UsbPorts.Count} 个 USB 设备。", $"A VM takes at most {UsbPorts.Count} USB devices at a time.", $"1 台の VM に同時に渡せる USB デバイスは {UsbPorts.Count} 台までです。"));
        var exe = Executable();
        if (!File.Exists(exe)) throw new FileNotFoundException(Text.Get("缺少 USB 组件：", "Missing USB component: ", "USB コンポーネントが見つかりません：") + exe);
        File.Delete(StopPath(c, port));
        var info = new ProcessStartInfo(exe) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var a in new[] { "forward", "--config", c.ConfigPath, "--device", device.InstanceId, "--port", port.ToString() }) info.ArgumentList.Add(a);
        using var process = Process.Start(info);
        return port;
    }

    /// <summary>Asks the forwarder on this port to give the device back; it ends, and its helper puts Windows' drivers back.</summary>
    public static void Detach(VmConfig c, int port) => File.WriteAllText(StopPath(c, port), DateTime.UtcNow.ToString("o"));

    /// <summary>The short name a device is shown and chosen by: eight hex digits of its key, so its serial number stays out of what is shown.</summary>
    public static string ShortId(HostUsbDevice d) => HelperKey(d.InstanceId)[..8];

    /// <summary>The plugged-in device a user named: by its short name, or by vendor:product where one device alone has those.</summary>
    public static HostUsbDevice Find(IReadOnlyList<HostUsbDevice> devices, string name)
    {
        var matches = devices.Where(d => ShortId(d).Equals(name, StringComparison.OrdinalIgnoreCase) || d.Ids.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new ArgumentException(Text.Get("没有这个 USB 设备：", "No such USB device: ", "その USB デバイスはありません：") + name),
            _ => throw new ArgumentException(Text.Get("有多个设备是这个编号，请用 usb-list 里的短名称。", "More than one device has those IDs; use the short name usb-list shows.", "その ID のデバイスが複数あります。usb-list が表示する短い名前を使ってください。")),
        };
    }

    /// <summary>Runs the helper's repair through UAC and waits for it: puts back what sessions that did not end left. True when nothing is left.</summary>
    public static bool Repair()
    {
        var info = new ProcessStartInfo(Executable()) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        info.ArgumentList.Add("recover");
        using var p = Process.Start(info) ?? throw new InvalidOperationException("The USB component did not start.");
        p.WaitForExit();
        try { return p.ExitCode == 0; } catch (InvalidOperationException) { return !RepairPending(); }
    }

    /// <summary>What a session is doing, or why it ended, in the user's language.</summary>
    public static string Describe(UsbSessionState s) => s.State switch
    {
        UsbSessionState.Starting => Text.Get("等待你在 Windows 的管理员提示里确认…", "Waiting for you to confirm Windows' administrator prompt…", "Windows の管理者確認で許可されるのを待っています…"),
        UsbSessionState.Preparing => Text.Get("正在准备设备…", "Preparing the device…", "デバイスを準備しています…"),
        UsbSessionState.Replug => Text.Get("请把设备拔下再插回：Windows 中仍有程序在使用它（例如“Apple 设备”应用之于 iPhone）。", "Unplug the device and plug it in again: something in Windows still uses it (for an iPhone, the Apple Devices app).", "デバイスを抜いて挿し直してください。Windows でまだ使用中のものがあります（iPhone の場合は Apple デバイス アプリ）。"),
        UsbSessionState.Connected => Text.Get("已交给虚拟机", "Given to the VM", "VM に接続済み"),
        _ => Why(s.Reason) ?? (s.Message is { Length: > 0 } m ? m : Text.Get("失败", "Failed", "失敗しました")),
    };

    static string? Why(string reason) => reason switch
    {
        UsbSessionState.Detached => Text.Get("已交回 Windows", "Back with Windows", "Windows に戻しました"),
        UsbSessionState.VmEnded => Text.Get("虚拟机已停止，设备已交回 Windows", "The VM stopped; the device is back with Windows", "VM が停止したため、デバイスを Windows に戻しました"),
        UsbSessionState.Unplugged => Text.Get("设备已拔出", "The device was unplugged", "デバイスが取り外されました"),
        UsbSessionState.Declined => Text.Get("没有获得管理员许可，设备仍归 Windows 使用", "No administrator approval: the device stays with Windows", "管理者の許可がないため、デバイスは Windows のままです"),
        UsbSessionState.Refused => Text.Get("这个设备不能交给虚拟机", "This device cannot be given to a VM", "このデバイスは VM に渡せません"),
        UsbSessionState.ForeignDriver => Text.Get("这台电脑上已装有别的 libusb-win32 驱动，Weims 不改动它", "Another libusb-win32 driver is installed on this PC; Weims leaves it alone", "この PC には別の libusb-win32 ドライバーがインストールされています。Weims は変更しません"),
        UsbSessionState.BadDriver => Text.Get("USB 驱动文件缺失或不对，请重新安装 Weims Manager", "The USB driver file is missing or not the expected one; reinstall Weims Manager", "USB ドライバーのファイルがないか、想定のものではありません。Weims Manager を再インストールしてください"),
        UsbSessionState.DiskInUse => Text.Get("Windows 正在使用这块盘：先关闭用到它的程序，或在 Windows 里弹出它", "Windows is using this disk: close what uses it, or eject it in Windows first", "Windows がこのディスクを使用中です。使っているアプリを閉じるか、先に Windows で取り出してください"),
        UsbSessionState.NotRestored => Text.Get("Windows 的驱动没有全部还原：把设备插好后，在 USB 页点“修复”", "Windows' drivers were not all put back: with the device plugged in, choose Repair on the USB page", "Windows のドライバーがすべては戻っていません。デバイスを接続して、USB ページの「修復」を選んでください"),
        UsbSessionState.NoRedirection => Text.Get("运行组件不支持 USB 重定向，请先更新运行组件", "The runtime has no USB redirection; update the runtime first", "このランタイムは USB リダイレクトに対応していません。先にランタイムを更新してください"),
        _ => null,
    };
}
