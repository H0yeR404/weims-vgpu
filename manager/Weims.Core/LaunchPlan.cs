// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Weims.Core;

public sealed record LaunchPlan(List<string> Arguments, Dictionary<string, string> Environment, string Name, string QmpSocket)
{
    public string Preview => string.Join(System.Environment.NewLine, Arguments.Select(a => a.StartsWith("isa-applesmc,osk=") ? "isa-applesmc,osk=<redacted>" : a));
    public const string DefaultOsk = "ourhardworkbythesewordsguardedpleasedontsteal(c)AppleComputerInc";
    public static string ResolveOsk(string? value) => string.IsNullOrEmpty(value) ? DefaultOsk : value;
    public static string Q(string path) => path.Replace('\\', '/').Replace(",", ",,");
    /// <summary>
    /// The command line follows the one upstream's reims-ctl gives an x86-64 guest on Windows (its qemu.rs):
    /// guest RAM is QEMU's shared RAM backend, which the library maps views of, and sound is two virtio
    /// devices with an HDA codec for OpenCore's chime. <paramref name="soundOutput"/> and
    /// <paramref name="soundInput"/> say whether Windows has an output and a recording device; unset, the host
    /// is asked.
    /// </summary>
    public static LaunchPlan Build(VmConfig c, EngineSettings engine, string run, string osk, string name, bool? soundOutput = null, bool? soundInput = null)
    {
        if (c.IsArm64) throw new InvalidOperationException("ARM64 requires reims-ctl.");
        c.Validate(); engine.Validate();
        osk = ResolveOsk(osk);
        if (osk.Length != 64 || osk.Any(ch => ch <= 32 || ch > 126 || ch == ',')) throw new InvalidDataException(Text.Get("WEIMS_OSK 覆盖值应为 64 个 ASCII 字符，不能包含空格或换行。移除该环境变量即可使用内置默认值。", "WEIMS_OSK must contain 64 ASCII characters without spaces or line breaks. Remove the override to use the built-in default.", "WEIMS_OSK は、空白や改行を含まない 64 文字の ASCII 文字列にしてください。組み込みの既定値を使うには、この上書き設定を削除してください。"));
        if (c.FreePointer && !engine.SupportsFreePointer) throw new InvalidOperationException(Text.Get("当前运行组件不支持自由鼠标。请用“一键准备运行环境”安装本项目的运行组件，或关闭此选项。", "This runtime does not support free pointer. Install this project's runtime with One-click setup, or disable the option.", "このランタイムはフリーポインターに対応していません。「ワンクリックセットアップ」でこのプロジェクトのランタイムをインストールするか、このオプションを無効にしてください。"));
        // The guest's microphone is Windows' default recording device only where the VM asks for it and both
        // devices exist: DirectSound opens the output with the input, and ends QEMU where there is none.
        bool output = soundOutput ?? SoundOutput(), microphone = c.Microphone && output && (soundInput ?? SoundInput());
        // QMP must not listen on TCP: the guest reaches the host's loopback ports through user-mode networking.
        // There is no -no-shutdown: QEMU exits when the guest powers off. With it, QEMU stayed behind as a
        // black window that kept the VM locked and its forwarded port taken until someone closed it.
        var qmpSocket = QmpEndpoint.PathFor(name);
        // Port 8 is USB 2 only. Keep the seven existing ports and the USB 3 numbering,
        // and stay within macOS's 15 logical ports per controller.
        bool trackpad = c.TrackpadGestures && engine.SupportsTrackpadGestures;
        bool nestedOff = engine.SupportsWhpxNestedOption;
        // Some existing VMs use the stock Skylake line plus vmx=on. With nesting disabled,
        // QEMU warns about VMX and its dependent MSR features on every vCPU. Restore the
        // stock line for this launch only, keeping check and leaving custom CPU models alone.
        string cpu = c.Cpu;
        if (nestedOff && cpu.Replace(",vmx=on,", ",") == VmConfig.DefaultCpu)
            cpu = VmConfig.DefaultCpu;
        var a = new List<string> {
            "-L", engine.Bios, "-name", name, "-machine", "q35,memory-backend=ram,max-ram-below-4g=1G",
            "-object", $"memory-backend-ram,id=ram,size={c.MemoryMiB}M,share=on", "-accel", nestedOff ? "whpx,nested-virt=off" : "whpx", "-m", $"{c.MemoryMiB}M",
            "-cpu", cpu, "-smp", $"{c.Cpus},sockets=1,cores={c.Cpus},threads=1",
            "-global", "ICH9-LPC.acpi-pci-hotplug-with-bridge-support=off", "-global", "ICH9-LPC.disable_s3=1", "-global", "ICH9-LPC.disable_s4=1",
            "-device", "pcie-root-port,bus=pcie.0,addr=0x1,slot=1,speed=16,width=32", "-device", "isa-applesmc,osk=" + osk,
            "-drive", $"if=pflash,format=raw,readonly=on,file={Q(c.FirmwareCode)}", "-drive", $"if=pflash,format=raw,file={Q(c.FirmwareVars)}", "-smbios", "type=2",
            "-device", "ich9-ahci,id=sata,addr=0x2",
            "-drive", $"id=opencore,if=none,format=raw,snapshot=on,file={Q(c.OpenCore)}", "-device", "ide-hd,bus=sata.2,drive=opencore,bootindex=1",
            "-drive", $"id=disk,if=none,format=qcow2,file={Q(c.Disk)}", "-device", "ide-hd,bus=sata.3,drive=disk,rotation_rate=1",
            "-vga", "none", "-device", $"reims-graphics-pci,id=gfx,bus=pcie.0,addr=0x4,romfile={Q(c.Rom)},resolution={c.Resolution}",
            "-device", $"qemu-xhci,id=xhci,addr=0x5,conditional-intr-mapping=on,p2={(trackpad ? 8 : 7)},p3=7", "-device", "usb-kbd,id=kbd,bus=xhci.0", "-device", "usb-tablet,id=tablet,bus=xhci.0",
            // DirectSound ends QEMU at its start where Windows has no output device. Unless the VM is given
            // the microphone, the guest's input records silence, from an audiodev of its own.
            "-audiodev", (output ? "dsound" : "none") + ",id=snd0", "-audiodev", "none,id=sndin",
            "-device", "virtio-sound-pci,id=audio,audiodev=snd0,addr=0x7,streams=1",
            "-device", $"virtio-sound-pci,id=audioin,audiodev={(microphone ? "snd0" : "sndin")},addr=0x8,streams=1,input-streams=1",
            "-device", "ich9-intel-hda,id=hda,addr=0x1b", "-device", "hda-output,bus=hda.0,audiodev=snd0",
            "-display", "none", "-monitor", "none", "-serial", $"file:{Q(Path.Combine(run, "serial.log"))}", "-msg", "timestamp=on",
            "-qmp", $"unix:{Q(qmpSocket)},server=on,wait=off"
        };
        a.InsertRange(a.IndexOf("-vga"), c.NetworkEnabled
            ? ["-netdev", $"user,id=net0,ipv6=off,hostfwd=tcp:127.0.0.1:{c.SshPort}-:22", "-device", $"virtio-net-pci,netdev=net0,id=net0,mac={c.Mac},addr=0x3"]
            : new[] { "-nic", "none" });
        if (c.RecoveryAttached) a.AddRange(new[] { "-drive", $"id=recovery,if=none,format=raw,snapshot=on,file={Q(c.Recovery)}", "-device", "ide-hd,bus=sata.4,drive=recovery" });
        if (trackpad)
            a.InsertRange(a.IndexOf("usb-tablet,id=tablet,bus=xhci.0") + 1, new[] { "-device", "usb-weims-trackpad,id=trackpad,bus=xhci.0,port=8" });
        // A VM that is given the system keys gets the media keys among them on a consumer control: macOS acts
        // on a USB keyboard's own mute usage and on neither of its volume usages, and the keyboard has none for
        // the playback keys. A VM that is not given them starts with the devices it had before.
        if (c.SystemKeys != "host" && engine.SupportsMediaKeys)
            a.InsertRange(a.IndexOf("usb-tablet,id=tablet,bus=xhci.0") + 1, new[] { "-device", "usb-media-keys,id=mediakeys,bus=xhci.0" });
        var env = new Dictionary<string, string> {
            ["PATH"] = Path.GetDirectoryName(engine.Qemu) + ";" + engine.RuntimeBin + ";" + System.Environment.GetEnvironmentVariable("PATH"),
            ["VK_LOADER_LAYERS_DISABLE"] = "~implicit~", ["REIMS_VGPU_LOG"] = "info", ["REIMS_VGPU_WINDOW_BORDERLESS"] = c.Borderless ? "1" : "0",
            ["REIMS_VGPU_WINDOW_FREE_POINTER"] = c.FreePointer ? "1" : "0",
            // The Intel profile records physical guest pixels, independent of Windows display scaling.
            ["WEIMS_WINDOW_PIXEL_SIZE"] = "1",
            // Only usb-weims-trackpad may deliver gestures. With it detached, gestures stay off.
            ["REIMS_VGPU_WINDOW_TRACKPAD"] = "usb"
        };
        // A runtime without the capability (EngineSettings.SupportsSystemKeys) does not read the variable, and
        // Windows keeps its keys: a start is not refused for it, since Manager offers no way to change the
        // setting on such a runtime.
        if (c.SystemKeys != "host") env["REIMS_VGPU_WINDOW_SYSTEM_KEYS"] = c.SystemKeys;
        foreach (var layer in new[] { "DISABLE_RTSS_LAYER", "DISABLE_VULKAN_OW_OVERLAY_LAYER", "DISABLE_VULKAN_OW_OBS_CAPTURE", "DISABLE_VK_LAYER_VALVE_steam_overlay_1", "DISABLE_VK_LAYER_VALVE_steam_fossilize_1", "DISABLE_VULKAN_OBS_CAPTURE" }) env[layer] = "1";
        return new(a, env, name, qmpSocket);
    }
    public ProcessStartInfo StartInfo(string executable, string workdir)
    {
        var p = new ProcessStartInfo(executable) { WorkingDirectory = workdir, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in Arguments) p.ArgumentList.Add(a);
        foreach (var pair in Environment) p.Environment[pair.Key] = pair.Value;
        foreach (var key in new[] { "REIMS_VGPU_WINDOW", "REIMS_WHPX_PF_INTERCEPT", "REIMS_WHPX_MMIO_BQL", "REIMS_WHPX_STATS", "WEIMS_OSK",
            "REIMS_VGPU_WINDOW_HOST_DRAG_URL", "REIMS_VGPU_WINDOW_HOST_DRAG_TOKEN", "REIMS_VGPU_WINDOW_DRAG_OUT_DIR" }) p.Environment.Remove(key);
        // Manager's own environment must not turn the system keys on for a VM that does not ask for them.
        if (!Environment.ContainsKey("REIMS_VGPU_WINDOW_SYSTEM_KEYS")) p.Environment.Remove("REIMS_VGPU_WINDOW_SYSTEM_KEYS");
        return p;
    }
    static bool SoundOutput()
    {
        try { return waveOutGetNumDevs() > 0; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }
    static bool SoundInput()
    {
        try { return waveInGetNumDevs() > 0; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint waveOutGetNumDevs();
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
}
