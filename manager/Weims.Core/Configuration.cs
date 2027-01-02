// SPDX-License-Identifier: GPL-2.0-or-later
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Weims.Core;

public class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    { if (EqualityComparer<T>.Default.Equals(field, value)) return false; field = value; Changed(name); return true; }
}

public sealed class VmConfig : Observable, IDataErrorInfo
{
    string? sshInput;
    public JsonObject Data { get; }
    public string ConfigPath { get; }
    public string DirectoryPath => Path.GetDirectoryName(Path.GetDirectoryName(ConfigPath))!;
    public string RuntimePath => Path.Combine(Path.GetDirectoryName(ConfigPath)!, "runtime.json");
    public Arm64Control.Guest? ArmSource { get; internal set; }
    public bool IsArm64 => Data["architecture"]?.GetValue<string>() == "arm64";
    public bool IsIntel => !IsArm64;
    public string LibraryLabel => $"{Name}  ·  {Architecture}";
    public string Architecture => IsArm64 ? "ARM64" : "Intel";
    public bool NetworkEnabled { get => Data["network_enabled"]?.GetValue<bool>() ?? true; set => Write("network_enabled", value); }
    public bool AudioEnabled { get => Data["audio_enabled"]?.GetValue<bool>() ?? true; set => Write("audio_enabled", value); }
    public string Name => Data["display_name"]?.GetValue<string>() ?? Path.GetFileName(DirectoryPath);
    public void RefreshLanguage() => Changed(nameof(Summary));
    public string Summary => Text.Get($"{Cpus} 核 · {MemoryMiB / 1024} GiB · {Resolution}", $"{Cpus} cores · {MemoryMiB / 1024} GiB · {Resolution}", $"{Cpus} コア · {MemoryMiB / 1024} GiB · {Resolution}");
    public VmConfig(string path, JsonObject data) { ConfigPath = Path.GetFullPath(path); Data = data; }
    public static VmConfig Load(string path) => new(path, JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? throw new InvalidDataException(Text.Get("配置为空。", "The configuration is empty.", "構成が空です。")));
    string ReadText(string key, string fallback = "") => Data[key]?.GetValue<string>() ?? fallback;
    int Number(string key, int fallback) => Data[key]?.GetValue<int>() ?? fallback;
    void Write<T>(string key, T value, [CallerMemberName] string? property = null) { Data[key] = JsonSerializer.SerializeToNode(value); Changed(property); Changed(nameof(Summary)); }
    public int Cpus { get => Number("cpus", 8); set => Write("cpus", value); }
    public int RootstockCpuLimit { get => Number("rootstock_cpu_limit", 8); set => Write("rootstock_cpu_limit", value); }
    public int MemoryMiB { get => Number("memory_mib", 8192); set => Write("memory_mib", value); }
    public string Resolution { get => ReadText("resolution", "1920x1080"); set => Write("resolution", value); }
    // No longer acted on: the window's size is the guest's mode, which upstream's window does by itself.
    // New VMs still get "auto" written, the name earlier versions know this behavior by.
    public string DisplayMode { get => ReadText("display_mode", "legacy"); set => Write("display_mode", value); }
    public string Disk { get => ReadText("active_disk"); set => Write("active_disk", value); }
    public string OpenCore { get => ReadText("opencore"); set => Write("opencore", value); }
    public string FirmwareCode { get => ReadText("firmware_code"); set => Write("firmware_code", value); }
    public string FirmwareVars { get => ReadText("firmware_vars"); set => Write("firmware_vars", value); }
    public string Rom { get => ReadText("rom"); set => Write("rom", value); }
    public string Mac { get => ReadText("mac"); set => Write("mac", value); }
    // Upstream's model and flags for an x86-64 macOS guest (reims-ctl's vm.rs and qemu.rs). EarlierCpu is what
    // the scripts of 1.2 and before wrote into configurations for their QEMU; it is read as the default.
    public const string DefaultCpu = "Skylake-Client-noTSX-IBRS,kvm=on,vendor=GenuineIntel,+invtsc,vmware-cpuid-freq=on,+ssse3,+sse4.2,+popcnt,+avx,+aes,+xsave,+xsaveopt,check";
    const string EarlierCpu = "Haswell-noTSX,stepping=3,vendor=GenuineIntel,+ssse3,+sse4.2,+popcnt,+avx,+avx2,+aes,+xsave,+xsaveopt,-arat,enforce";
    public string Cpu => ReadText("cpu", DefaultCpu) is var cpu && cpu == EarlierCpu ? DefaultCpu : cpu;
    // Legacy key. QMP now uses a Unix domain socket (see QmpEndpoint); the value is only written so that
    // older versions, which validate it, can still open this configuration. It is never listened on.
    public int QmpPort { get => Number("qmp_port", 4444); set => Write("qmp_port", value); }
    public int SshPort { get => Number("ssh_port", 2222); set => Write("ssh_port", value); }
    public string SshPortInput { get => sshInput ?? SshPort.ToString(); set { sshInput = value; if (int.TryParse(value, out int n)) SshPort = n; Changed(); } }
    public string Error => "";
    public string this[string property] => property is nameof(SshPortInput)
        && (!int.TryParse(SshPortInput, out var n) || (n < 1024 && !(IsArm64 && n == 0)) || n > 65535) ? Text.Get("请输入 1024–65535 的整数端口。", "Enter an integer port between 1024 and 65535.", "1024〜65535 の整数でポートを入力してください。") : "";
    public bool Borderless { get => Data["borderless"]?.GetValue<bool>() ?? false; set => Write("borderless", value); }
    public bool FreePointer { get => Data["free_pointer"]?.GetValue<bool>() ?? false; set => Write("free_pointer", value); }
    /// <summary>Forward multi-finger gestures to the focused VM by default on supported runtimes.</summary>
    public bool TrackpadGestures
    {
        get => !Data.TryGetPropertyValue("trackpad_gestures", out var value) || (value is JsonValue v && v.TryGetValue<bool>(out var on) && on);
        set => Write("trackpad_gestures", value);
    }
    /// <summary>
    /// When the keys Windows acts on itself (the Windows keys, Alt+Tab, Alt+Esc, Ctrl+Esc, Print Screen, and
    /// the volume, mute and playback keys) go to the guest: "host" never, "focused" while the VM's window has
    /// the keyboard, "fullscreen" only while it is also full screen. A VM that is given them gets a USB
    /// consumer control for the media keys (LaunchPlan), since macOS does not act on the volume keys of a USB
    /// keyboard's own page. A configuration without the key reads "host", which is what every version before
    /// this one did.
    /// </summary>
    public string SystemKeys { get => ReadText("system_keys", "host"); set => Write("system_keys", value); }
    /// <summary>The guest records from Windows' default recording device. Off, it records silence.</summary>
    public bool Microphone { get => Data["microphone"] is JsonValue v && v.TryGetValue<bool>(out var on) && on; set => Write("microphone", value); }
    public string Recovery { get => ReadText("recovery_image"); set => Write("recovery_image", value); }
    public bool RecoveryAttached { get => Data["recovery_attached"]?.GetValue<bool>() ?? false; set => Write("recovery_attached", value); }
    // Guest Tools. All of these keys are optional: a configuration without them behaves exactly as before,
    // and older versions keep these keys untouched because unknown keys in Data are written back as they are.
    public bool IntegrationEnabled { get => Data["integration_enabled"]?.GetValue<bool>() ?? false; set => Write("integration_enabled", value); }
    public int IntegrationPort { get => Number("integration_port", Integration.DefaultPort(this)); set => Write("integration_port", value); }
    public string ClipboardMode { get => ReadText("clipboard_mode", "text"); set => Write("clipboard_mode", value); }
    /// <summary>
    /// Files copied on one side can be pasted on the other; on by default, and only while the clipboard is shared
    /// at all. A value that is no boolean reads as the default here and is refused by Validate.
    /// </summary>
    public bool ClipboardFiles { get => Data["clipboard_files"] is not JsonValue v || !v.TryGetValue<bool>(out var on) || on; set => Write("clipboard_files", value); }
    /// <summary>The Windows folders the guest may mount. Entries that cannot be read are left out here and refused by Validate.</summary>
    public IReadOnlyList<ShareConfig> Shares
    {
        get => Data["shares"] is JsonArray a ? [.. a.Select(ShareConfig.Read).OfType<ShareConfig>()] : [];
        set { Data["shares"] = new JsonArray([.. value.Select(s => (JsonNode)s.ToJson())]); Changed(); }
    }
    /// <summary>
    /// Most the guest may send to this machine, in MiB per second; 0, the default, for no limit. On the runtime
    /// of 1.2 and earlier a fast upload made the guest's picture stutter (a window drag fell from 32 frames per
    /// second to between 5 and 11). On the runtime built from upstream it did not (56 against 58 at 41 MiB/s,
    /// measured 2026-11-25), so nothing is limited unless the user asks for it.
    /// </summary>
    public const int DefaultUploadLimitMiB = 0, MaxUploadLimitMiB = 1024;
    public int UploadLimitMiB { get => Number("upload_limit_mib", DefaultUploadLimitMiB); set => Write("upload_limit_mib", value); }
    // Which runtime's guest drivers and option ROM the VM's boot files hold (BootImage.SetId), or OwnBootFiles for
    // files the user supplied, which are never replaced. Absent in a VM made by a version before the upstream engine.
    public const string OwnBootFiles = "own";
    public string BootSet { get => ReadText("boot_set"); set => Write("boot_set", value); }

    public void Validate(bool files = true)
    {
        if (Data["network_enabled"] is { } net && (net is not JsonValue flagNet || !flagNet.TryGetValue<bool>(out _)))
            throw new InvalidDataException(Text.Get("network_enabled 应为 true 或 false。", "network_enabled must be true or false.", "network_enabled は true か false にしてください。"));
        if (this[nameof(SshPortInput)] != "") throw new InvalidDataException(Text.Get("端口输入无效，请返回硬件与网络页面修正。", "Invalid port input. Correct it on the Hardware & Network page.", "ポートの入力が無効です。「ハードウェアとネットワーク」ページで修正してください。"));
        // Older ARM64 guests can keep their original vCPU request when other settings change.
        if (IsArm64 && (Cpus < 1 || Cpus > Arm64Control.MaxCpus && Cpus != ArmSource?.Arm64?.Cpus))
            throw new InvalidDataException(Text.Get("ARM64 核心数应在 1–16 之间。", "ARM64 vCPUs must be between 1 and 16.", "ARM64 の vCPU は 1～16 にしてください。"));
        if (IsArm64 && RootstockCpuLimit is not (8 or 12 or 16))
            throw new InvalidDataException(Text.Get("Rootstock 核心上限只能选 8、12 或 16。", "Choose a Rootstock vCPU limit of 8, 12 or 16.", "Rootstock の vCPU 上限は 8、12、16 から選んでください。"));
        if (IsIntel && (Cpus < 2 || Cpus > 64)) throw new InvalidDataException(Text.Get("CPU 核心数应在 2–64 之间。", "CPU cores must be between 2 and 64.", "CPU コア数は 2〜64 にしてください。"));
        if (MemoryMiB < 4096 || MemoryMiB > 262144 || MemoryMiB % 1024 != 0) throw new InvalidDataException(Text.Get("内存应为 4096–262144 MiB，且为 1024 的整数倍。", "Memory must be 4096–262144 MiB in multiples of 1024.", "メモリは 4096〜262144 MiB で、1024 の倍数にしてください。"));
        var m = Regex.Match(Resolution, @"^(\d{3,4})x(\d{3,4})$");
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out int w) || !int.TryParse(m.Groups[2].Value, out int h) || w < 800 || w > 4096 || h < 600 || h > 2160)
            throw new InvalidDataException(Text.Get("分辨率格式为 2560x1440；支持宽 800–4096、高 600–2160。", "Use a resolution such as 2560x1440. Supported width: 800–4096; height: 600–2160.", "解像度は 2560x1440 のように指定してください。対応する幅は 800〜4096、高さは 600〜2160 です。"));
        if (DisplayMode is not ("legacy" or "auto" or "fixed"))
            throw new InvalidDataException(Text.Get("显示模式应为 legacy、auto 或 fixed。", "Display mode must be legacy, auto or fixed.", "表示モードは legacy、auto、fixed のいずれかにしてください。"));
        if (SshPort < 1024 && !(IsArm64 && SshPort == 0) || SshPort > 65535)
            throw new InvalidDataException(Text.Get("SSH 转发端口应为 1024–65535 之间的整数。", "The SSH forwarding port must be an integer between 1024 and 65535.", "SSH 転送ポートは 1024〜65535 の整数にしてください。"));
        if (!Integration.InRange(IntegrationPort))
            throw new InvalidDataException(Text.Get($"集成端口应在 {Integration.PortBase}–{Integration.PortBase + Integration.PortCount - 1} 之间。", $"The integration port must be between {Integration.PortBase} and {Integration.PortBase + Integration.PortCount - 1}.", $"連携ポートは {Integration.PortBase}〜{Integration.PortBase + Integration.PortCount - 1} にしてください。"));
        if (SystemKeys is not ("host" or "focused" or "fullscreen"))
            throw new InvalidDataException(Text.Get("system_keys 应为 host、focused 或 fullscreen。", "system_keys must be host, focused or fullscreen.", "system_keys は host、focused、fullscreen のいずれかにしてください。"));
        if (Data.TryGetPropertyValue("trackpad_gestures", out var gestures) && (gestures is not JsonValue pad || !pad.TryGetValue<bool>(out _)))
            throw new InvalidDataException(Text.Get("trackpad_gestures 应为 true 或 false。", "trackpad_gestures must be true or false.", "trackpad_gestures は true または false にしてください。"));
        if (Data["microphone"] is { } microphone && (microphone is not JsonValue mic || !mic.TryGetValue<bool>(out _)))
            throw new InvalidDataException(Text.Get("microphone 应为 true 或 false。", "microphone must be true or false.", "microphone は true または false にしてください。"));
        if (ClipboardMode is not ("off" or "text"))
            throw new InvalidDataException(Text.Get("剪贴板模式应为 off 或 text。", "Clipboard mode must be off or text.", "クリップボードのモードは off または text にしてください。"));
        if (Data["clipboard_files"] is { } pasteFiles && (pasteFiles is not JsonValue flag || !flag.TryGetValue<bool>(out _)))
            throw new InvalidDataException(Text.Get("clipboard_files 应为 true 或 false。", "clipboard_files must be true or false.", "clipboard_files は true または false にしてください。"));
        if (Data["shares"] is { } shares && (shares is not JsonArray list || Shares.Count != list.Count))
            throw new InvalidDataException(Text.Get("共享文件夹设置无法读取。", "The shared folder settings cannot be read.", "共有フォルダーの設定を読み込めません。"));
        if (ShareConfig.Problem(Shares) is { } problem) throw new InvalidDataException(problem);
        if (UploadLimitMiB < 0 || UploadLimitMiB > MaxUploadLimitMiB)
            throw new InvalidDataException(Text.Get($"上传限速应为 0–{MaxUploadLimitMiB} MiB/s，0 表示不限。", $"The upload limit must be 0–{MaxUploadLimitMiB} MiB/s; 0 means no limit.", $"アップロード上限は 0〜{MaxUploadLimitMiB} MiB/s にしてください。0 は無制限です。"));
        if (IsArm64)
        {
            if (!Path.IsPathFullyQualified(Disk) || files && !File.Exists(Disk))
                throw new FileNotFoundException(Text.Get("找不到 ARM64 系统盘。", "ARM64 disk not found.", "ARM64 のディスクが見つかりません。"));
            return;
        }
        if (!Regex.IsMatch(Mac, @"^([0-9a-fA-F]{2}:){5}[0-9a-fA-F]{2}$")) throw new InvalidDataException(Text.Get("MAC 地址格式错误。", "Invalid MAC address format.", "MAC アドレスの形式が無効です。"));
        foreach (var path in new[] { Disk, OpenCore, FirmwareCode, FirmwareVars, Rom }.Concat(RecoveryAttached ? new[] { Recovery } : Array.Empty<string>()))
        {
            if (!Path.IsPathFullyQualified(path) || path.Any(c => c < 32)) throw new InvalidDataException(Text.Get("文件路径必须是完整的本地路径。", "File paths must be absolute local paths.", "ファイルパスはローカルの絶対パスで指定してください。"));
            if (files && !File.Exists(path)) throw new FileNotFoundException(Text.Get("缺少文件：", "Missing file: ", "ファイルが見つかりません：") + path);
        }
        if (Cpu.Any(c => c < 32)) throw new InvalidDataException(Text.Get("CPU 配置无效。", "Invalid CPU configuration.", "CPU の構成が無効です。"));
    }
    public void Save() { Validate(); JsonFiles.Write(ConfigPath, Data); }
    /// <summary>
    /// Writes just the given keys into the stored configuration and leaves the rest of the file as it is.
    /// For settings that may change while the VM runs: edits to other fields that the user has not
    /// saved yet must not slip into the file along with them.
    /// </summary>
    public void SaveOnly(params string[] keys)
    {
        if (IsArm64 && !File.Exists(ConfigPath)) { Save(); return; }
        var stored = Load(ConfigPath);
        // Validate against the same controller snapshot without copying pending hardware edits.
        stored.ArmSource = ArmSource;
        foreach (var key in keys) { if (Data[key] is { } value) stored.Data[key] = value.DeepClone(); else stored.Data.Remove(key); }
        stored.Validate(false);
        JsonFiles.Write(ConfigPath, stored.Data);
    }
}

public sealed class EngineSettings : Observable
{
    string qemu = "", runtimeBin = "", bios = "", powerShell = "pwsh.exe";
    public string PowerShell { get => powerShell; set => Set(ref powerShell, value); }
    public string Qemu { get => qemu; set => Set(ref qemu, value); }
    public string RuntimeBin { get => runtimeBin; set => Set(ref runtimeBin, value); }
    public string Bios { get => bios; set => Set(ref bios, value); }
    public string ImageTool => Path.Combine(Path.GetDirectoryName(Qemu) ?? "", "qemu-img.exe");
    public bool SupportsFreePointer => Has("free-pointer");
    /// <summary>The display window enters and leaves full screen while the VM runs, and takes VmWindow's message.</summary>
    public bool SupportsFullScreen => Has("full-screen");
    /// <summary>With the free pointer, the Windows keys go to the guest while the pointer is over the VM's image.</summary>
    public bool SupportsSuperKey => Has("super-key");
    /// <summary>The display window reads REIMS_VGPU_WINDOW_SYSTEM_KEYS (VmConfig.SystemKeys).</summary>
    public bool SupportsSystemKeys => Has("system-keys");
    /// <summary>QEMU has the USB multitouch device and the window can route Precision Touchpad input.</summary>
    public bool SupportsTrackpadGestures => Has("trackpad-gestures");
    /// <summary>WHPX accepts the nested-virt option in this version of QEMU.</summary>
    public bool SupportsWhpxNestedOption => Has("whpx-nested-virt");
    /// <summary>QEMU has the usb-media-keys device, a consumer control the keyboard's media keys go to.</summary>
    public bool SupportsMediaKeys => Has("media-keys");
    /// <summary>The runtime's reims-util makes boot images for every model in MacModel.Choices, not upstream's two alone.</summary>
    public bool SupportsMacModels => Has("mac-models");
    /// <summary>QEMU's display device passes a request to shut down now to the guest's drivers (VmService.ShutdownNow).</summary>
    public bool SupportsStopRequest => Has("stop-request");
    /// <summary>QEMU's display device counts the frames its windows presented, in its x-frames (VmMonitor).</summary>
    public bool SupportsFrameCount => Has("frame-count");
    /// <summary>QEMU has its usb-redir device, through which a host USB device is given to the guest (UsbPorts).</summary>
    public bool SupportsUsbRedir => Has("usb-redir");
    /// <summary>
    /// Whether weims-runtime.json beside QEMU, the record of a runtime this project built (scripts/build.ps1),
    /// names the capability: something the build adds to upstream's. The library is linked into QEMU, so the
    /// record names QEMU's size, and one beside another QEMU counts for nothing. An upstream build of the
    /// user's own has no record; it runs VMs with upstream's behavior alone.
    /// </summary>
    bool Has(string capability)
    {
        try
        {
            var record = JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(Qemu)!, "weims-runtime.json")))!;
            return record["format"]?.GetValue<int>() == 1 && record["qemu_bytes"]?.GetValue<long>() == new FileInfo(Qemu).Length &&
                record["capabilities"] is JsonArray list && list.Any(item => item?.GetValue<string>() == capability);
        } catch { return false; }
    }
    public void Validate()
    {
        // reims-vgpu-compile.exe is the library's helper process; the library starts it from beside QEMU.
        foreach (var p in new[] { Qemu, ImageTool, Path.Combine(Path.GetDirectoryName(Qemu) ?? "", "reims-vgpu-compile.exe") })
            if (!File.Exists(p)) throw new FileNotFoundException(Text.Get("缺少运行组件：", "Missing runtime component: ", "ランタイムのコンポーネントが見つかりません：") + p);
        if (!Directory.Exists(RuntimeBin) || !Directory.Exists(Bios)) throw new InvalidDataException(Text.Get("请选择运行库目录和 QEMU 固件目录。", "Select the runtime dependency directory and QEMU firmware directory.", "ランタイムの依存ファイルのディレクトリと、QEMU のファームウェアのディレクトリを選択してください。"));
    }
}

public static class JsonFiles
{
    public static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
        try { File.Move(temp, path, true); } finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
