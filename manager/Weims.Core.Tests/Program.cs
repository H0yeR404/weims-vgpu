// SPDX-License-Identifier: GPL-2.0-or-later
// Dependency-free contract tests: no VM is started and no user disk is opened.
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Weims.Core;

int passed = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL: " + name); Console.WriteLine("PASS " + name); passed++; }
void Reject(Action action, string name) { try { action(); } catch (Exception) { Check(true, name); return; } throw new Exception("FAIL: " + name); }
var temp = Path.Combine(Path.GetTempPath(), "weims-contract-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
try
{
    var profiles = Path.Combine(temp, "profiles");
    var application = Path.Combine(temp, "application"); Directory.CreateDirectory(application);
    var stable = Path.Combine(profiles, "Weims", "Manager");
    var preview = Path.Combine(profiles, "Weims", "Manager-Preview");
    Check(ProfileDirectory.Resolve(null, application, profiles) == stable, "fresh stable install uses stable profile");
    Directory.CreateDirectory(stable);
    Check(ProfileDirectory.Resolve(null, application, profiles) == stable, "existing stable profile retained");
    Directory.CreateDirectory(preview);
    Check(ProfileDirectory.Resolve(null, application, profiles) == preview, "preview promotion keeps preview library and settings");
    File.WriteAllText(Path.Combine(application, "profile-directory.txt"), stable);
    Check(ProfileDirectory.Resolve(null, application, profiles) == stable, "updater profile marker takes precedence for GUI and CLI");
    Check(ProfileDirectory.Resolve(preview, application, profiles) == preview, "explicit profile overrides update marker");
    Check(Path.IsPathFullyQualified(ProfileDirectory.Resolve("relative-profile", application, profiles)), "relative explicit profile normalized");
    File.WriteAllText(Path.Combine(application, "profile-directory.txt"), Path.Combine(temp,"missing"));
    Check(ProfileDirectory.Resolve(null, application, profiles) == preview, "missing updater profile falls back to existing preview");
    File.WriteAllText(Path.Combine(application, "profile-directory.txt"), "relative-marker");
    Check(ProfileDirectory.Resolve(null, application, profiles) == preview, "relative marker is not adopted");
    string FileAt(string name) { var p = Path.Combine(temp, name); File.WriteAllText(p, "test"); return p; }
    var engine = new EngineSettings { Qemu = FileAt("qemu-system-x86_64.exe"), RuntimeBin = temp, Bios = temp };
    FileAt("qemu-img.exe"); FileAt("reims-vgpu-compile.exe");
    var c = new VmConfig(Path.Combine(temp,"vm","state","config.json"), new JsonObject { ["future_field"] = "preserve me" });
    c.Cpus = 8; c.MemoryMiB = 8192; c.Resolution = "1920x1080"; c.Mac = "52:54:00:12:34:56";
    c.QmpPort = 4550; c.SshPort = 2330; c.Disk = FileAt("disk , 测试.qcow2"); c.OpenCore = FileAt("OpenCore.img"); c.FirmwareCode = FileAt("CODE.fd"); c.FirmwareVars = FileAt("VARS.fd"); c.Rom = FileAt("Graphics.rom");
    c.Save(); Check(VmConfig.Load(c.ConfigPath).Data["future_field"]!.GetValue<string>() == "preserve me", "unknown config fields survive save");
    {
        // Manager selects the VM last started: the runtime record stays after a VM stops.
        VmConfig Vm(string name) { var v = new VmConfig(Path.Combine(temp, "recent-" + name, "state", "config.json"), new JsonObject()); Directory.CreateDirectory(Path.GetDirectoryName(v.ConfigPath)!); return v; }
        var never = Vm("never"); var older = Vm("older"); var newer = Vm("newer"); var unnamed = Vm("unnamed");
        Check(VmService.MostRecentlyRun([never, Vm("never2")]) == never && VmService.MostRecentlyRun([]) == null, "with no VM ever started the first one is selected, none for an empty library");
        JsonFiles.Write(older.RuntimePath, new { pid = 1, started_utc = "2026-12-09T11:28:56.1111074Z" });
        JsonFiles.Write(newer.RuntimePath, new { pid = 2, started_utc = "2026-12-09T15:45:28.0000000Z" });
        Check(VmService.MostRecentlyRun([never, older, newer]) == newer && VmService.MostRecentlyRun([newer, older]) == newer, "the VM started last is selected, wherever it is in the library");
        JsonFiles.Write(unnamed.RuntimePath, new { pid = 3 }); File.SetLastWriteTimeUtc(unnamed.RuntimePath, new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc));
        Check(VmService.MostRecentlyRun([older, unnamed, newer]) == unnamed, "a runtime record without a start time counts by its own time");
        File.WriteAllText(newer.RuntimePath, "{ broken");
        Check(VmService.LastStarted(newer) == null && VmService.MostRecentlyRun([newer, older]) == older, "an unreadable runtime record counts as never started");
    }
    var freePorts = GuidedSetup.FreePorts();
    Check(freePorts.Qmp != freePorts.Ssh && freePorts.Qmp >= 1024 && freePorts.Ssh >= 1024, "guided setup selects distinct nonprivileged ports");
    Reject(() => GuidedSetup.Create("../escape", Path.Combine(temp,"guided"),null,200,engine,temp,new Progress<string>(),default).GetAwaiter().GetResult(), "guided setup rejects path traversal before downloading");
    Reject(() => GuidedSetup.Create("valid", temp,null,200,engine,temp,new Progress<string>(),default).GetAwaiter().GetResult(), "guided setup refuses existing destination before downloading");
    Reject(() => GuidedSetup.Create("valid",Path.Combine(temp,"guided"),FileAt("bad.iso"),200,engine,temp,new Progress<string>(),default).GetAwaiter().GetResult(), "guided setup refuses ISO before downloading");
    var plan = LaunchPlan.Build(c, engine, temp, new string('s',64), "test-vm");
    Check(plan.Arguments.Any(a => a.Contains("disk ,, 测试.qcow2")), "QEMU keyval comma escaping");
    // Guest Tools must not reach QEMU at all: same arguments and environment whether integration is on or off.
    Check(!c.IntegrationEnabled && c.ClipboardMode == "text" && Integration.InRange(c.IntegrationPort), "Guest Tools integration is off by default with a port inside its range");
    c.IntegrationEnabled = true; c.ClipboardMode = "off"; c.IntegrationPort = Integration.PortBase + 63;
    var integrated = LaunchPlan.Build(c, engine, temp, new string('s',64), "test-vm");
    Check(integrated.Arguments.SequenceEqual(plan.Arguments) && integrated.Environment.OrderBy(p => p.Key).SequenceEqual(plan.Environment.OrderBy(p => p.Key)), "Guest Tools integration does not change the QEMU command line or environment");
    c.IntegrationPort = Integration.PortBase + 64; Reject(() => c.Validate(false), "integration port outside its range rejected");
    c.IntegrationPort = Integration.PortBase; c.ClipboardMode = "everything"; Reject(() => c.Validate(false), "unknown clipboard mode rejected");
    foreach (var key in new[] { "integration_enabled", "clipboard_mode", "integration_port" }) c.Data.Remove(key);
    Check(plan.Arguments.Contains("q35,memory-backend=ram,max-ram-below-4g=1G") && plan.Arguments.Contains("memory-backend-ram,id=ram,size=8192M,share=on"), "guest RAM is the shared backend the library maps");
    Check(plan.Arguments[plan.Arguments.IndexOf("-accel") + 1] == "whpx" && !plan.Arguments.Any(a => a.Contains("guest-memory") || a.Contains("x-speed") || a.Contains("usb-audio")), "no option of the earlier QEMU remains");
    Check(plan.Arguments[plan.Arguments.IndexOf("-cpu") + 1] == VmConfig.DefaultCpu, "upstream CPU model by default");
    c.Data["cpu"] = "Haswell-noTSX,stepping=3,vendor=GenuineIntel,+ssse3,+sse4.2,+popcnt,+avx,+avx2,+aes,+xsave,+xsaveopt,-arat,enforce";
    Check(c.Cpu == VmConfig.DefaultCpu, "CPU line written for the earlier QEMU is read as the default");
    c.Data["cpu"] = "Skylake-Client,check"; Check(c.Cpu == "Skylake-Client,check", "CPU line of the user's own retained"); c.Data.Remove("cpu");
    var withSound = LaunchPlan.Build(c, engine, temp, new string('s',64), "test-vm", true).Arguments; var silent = LaunchPlan.Build(c, engine, temp, new string('s',64), "test-vm", false).Arguments;
    Check(withSound.Contains("dsound,id=snd0") && silent.Contains("none,id=snd0") && !silent.Any(a => a.StartsWith("dsound")), "sound goes to DirectSound only where Windows has an output device");
    Check(withSound.Contains("virtio-sound-pci,id=audioin,audiodev=sndin,addr=0x8,streams=1,input-streams=1") && withSound.Contains("none,id=sndin"), "the host microphone is not given to the guest");
    const string micOn = "virtio-sound-pci,id=audioin,audiodev=snd0,addr=0x8,streams=1,input-streams=1", micOff = "virtio-sound-pci,id=audioin,audiodev=sndin,addr=0x8,streams=1,input-streams=1";
    Check(!c.Microphone && LaunchPlan.Build(c, engine, temp, new string('s',64), "test-vm", true, true).Arguments.SequenceEqual(withSound), "a VM that does not ask for the microphone starts as before, recording device or not");
    c.Microphone = true;
    var recording = LaunchPlan.Build(c, engine, temp, new string('s',64), "test-vm", true, true).Arguments;
    Check(recording.Contains(micOn) && !recording.Contains(micOff) && recording.Contains("dsound,id=snd0"), "a VM that asks for the microphone records from DirectSound");
    Check(LaunchPlan.Build(c, engine, temp, new string('s',64), "test-vm", true, false).Arguments.SequenceEqual(withSound), "without a recording device the guest records silence");
    Check(LaunchPlan.Build(c, engine, temp, new string('s',64), "test-vm", false, true).Arguments.SequenceEqual(silent), "without an output device DirectSound is not opened for the microphone either");
    c.Save(); Check(VmConfig.Load(c.ConfigPath).Microphone, "the microphone setting persists");
    c.Data["microphone"] = "yes"; Reject(() => c.Validate(), "a microphone value that is no boolean is rejected"); Check(!c.Microphone, "and reads as off");
    c.Microphone = false; c.Save();
    // The guest reaches host loopback TCP through user-mode networking, so QMP must never listen on TCP.
    Check(!plan.Arguments.Contains("-no-shutdown"), "QEMU exits when the guest powers off instead of staying behind");
    int qmpAt = plan.Arguments.IndexOf("-qmp");
    Check(qmpAt >= 0 && plan.Arguments[qmpAt + 1] == "unix:" + LaunchPlan.Q(plan.QmpSocket) + ",server=on,wait=off", "QMP uses a Unix domain socket");
    Check(!plan.Arguments.Any(a => a.StartsWith("tcp:")) && plan.Arguments.Count(a => a.Contains("tcp:")) == 1 && plan.Arguments.Single(a => a.Contains("tcp:")).Contains("hostfwd=tcp:127.0.0.1:2330-:22"), "SSH forwarding is the only TCP endpoint QEMU opens");
    Check(Path.IsPathFullyQualified(plan.QmpSocket) && Path.GetDirectoryName(plan.QmpSocket) == QmpEndpoint.Folder() && Encoding.UTF8.GetByteCount(plan.QmpSocket) <= QmpEndpoint.MaxPathBytes, "QMP socket lives in the short per-user folder");
    Check(LaunchPlan.Build(c,engine,temp,new string('s',64),"test-vm").QmpSocket == plan.QmpSocket && LaunchPlan.Build(c,engine,temp,new string('s',64),"other-vm").QmpSocket != plan.QmpSocket, "QMP socket path follows the per-launch name");
    Reject(() => QmpEndpoint.PathFor("test-vm", Path.Combine(temp, new string('d', 100))), "over-long QMP socket path rejected before launch");
    string socketFolder = Path.Combine(temp, "q"), leftover = Path.Combine(socketFolder, "old.sock"), outside = Path.Combine(temp, "outside.sock"), other = Path.Combine(socketFolder, "keep.txt");
    Directory.CreateDirectory(socketFolder); File.WriteAllText(leftover, ""); File.WriteAllText(outside, ""); File.WriteAllText(other, "");
    QmpEndpoint.Prepare(Path.Combine(socketFolder, "new.sock"), outside); QmpEndpoint.Prepare(Path.Combine(socketFolder, "new.sock"), other);
    Check(File.Exists(outside) && File.Exists(other), "socket cleanup never deletes outside its folder or other file types");
    QmpEndpoint.Prepare(Path.Combine(socketFolder, "new.sock"), leftover);
    Check(!File.Exists(leftover), "leftover socket of the previous launch removed");
    Check(!plan.Preview.Contains(new string('s',64)) && plan.Preview.Contains("<redacted>"), "preview redacts secret");
    Check(LaunchPlan.Build(c,engine,temp,"","test").Arguments.Contains("isa-applesmc,osk=" + LaunchPlan.DefaultOsk), "empty SMC uses built-in default");
    Check(LaunchPlan.ResolveOsk(null) == LaunchPlan.DefaultOsk, "unset environment uses built-in default");
    Check(LaunchPlan.ResolveOsk(new string('s',64)) == new string('s',64), "explicit SMC override retained");
    Reject(()=>LaunchPlan.Build(c,engine,temp,new string('s',63),"test"), "short SMC value rejected");
    Reject(()=>LaunchPlan.Build(c,engine,temp,new string('s',63)+" ","test"), "SMC whitespace rejected");
    Check(plan.StartInfo(engine.Qemu,temp).ArgumentList.SequenceEqual(plan.Arguments), "arguments preserve boundaries without shell evaluation");
    c.Borderless=true; Check(LaunchPlan.Build(c,engine,temp,new string('s',64),"test").Environment["REIMS_VGPU_WINDOW_BORDERLESS"]=="1", "borderless env mapping");
    c.FreePointer=true; Reject(()=>LaunchPlan.Build(c,engine,temp,new string('s',64),"test"), "free pointer gated by backend capability"); c.FreePointer=false;
    foreach (var size in new[] { "2560x1440", "3440x1440", "3840x2160", "4096x2160" }) { c.Resolution=size; c.Validate(); Check(true, "larger startup mode accepted: " + size); }
    foreach (var size in new[] { "0x0", "799x600", "800x599", "4097x2160", "3840x2161", "2560x1440,guest-memory=off" }) { c.Resolution=size; Reject(()=>c.Validate(), "invalid mode rejected: " + size); }
    c.Resolution="1920x1080";
    Check(!plan.Environment.ContainsKey("WEIMS_DISPLAY_MODE"), "no display policy is passed: the window's size is the guest's mode");
    c.DisplayMode="fixed"; LaunchPlan.Build(c,engine,temp,"","test"); Check(true, "a display mode stored by an earlier version does not block a start");
    c.DisplayMode="auto"; c.Save(); Check(VmConfig.Load(c.ConfigPath).DisplayMode=="auto", "display mode key persists for earlier versions");
    var record = Path.Combine(temp,"weims-runtime.json");
    JsonFiles.Write(record, new { format=1, capabilities=new[] { "free-pointer" }, qemu_bytes=new FileInfo(engine.Qemu).Length });
    c.FreePointer=true; Check(engine.SupportsFreePointer && LaunchPlan.Build(c,engine,temp,"","test").Environment["REIMS_VGPU_WINDOW_FREE_POINTER"]=="1", "runtime record enables free pointer");
    JsonFiles.Write(record, new { format=1, capabilities=Array.Empty<string>(), qemu_bytes=new FileInfo(engine.Qemu).Length }); Check(!engine.SupportsFreePointer, "record without the capability does not enable it");
    JsonFiles.Write(record, new { format=1, capabilities=new[] { "free-pointer" }, qemu_bytes=new FileInfo(engine.Qemu).Length + 1 }); Check(!engine.SupportsFreePointer, "record beside another QEMU counts for nothing");
    JsonFiles.Write(record, new { format=1, capabilities=new[] { "free-pointer", "full-screen", "super-key" }, qemu_bytes=new FileInfo(engine.Qemu).Length });
    Check(engine.SupportsFullScreen && engine.SupportsSuperKey, "runtime record names full screen and the Windows key");
    JsonFiles.Write(record, new { format=1, capabilities=new[] { "free-pointer" }, qemu_bytes=new FileInfo(engine.Qemu).Length });
    Check(!engine.SupportsFullScreen && !engine.SupportsSuperKey, "a 1.2.0 runtime record names neither");
    Check(!engine.SupportsStopRequest, "a runtime record without stop-request offers no shutdown now");
    JsonFiles.Write(record, new { format=1, capabilities=new[] { "free-pointer", "stop-request" }, qemu_bytes=new FileInfo(engine.Qemu).Length });
    Check(engine.SupportsStopRequest, "runtime record names the request to shut down now");
    var stopRequest = VmService.StopRequest();
    Check(stopRequest["path"]!.GetValue<string>() == "/machine/peripheral/gfx" && stopRequest["property"]!.GetValue<string>() == "x-stop-request" && stopRequest["value"]!.GetValue<bool>()
        && LaunchPlan.Build(c,engine,temp,"","test").Arguments.Any(a => a.StartsWith("reims-graphics-pci,id=gfx,")), "the request to shut down now names the display device the command line makes");
    Check(!engine.SupportsFrameCount, "a runtime record without frame-count has no frame rate");
    var frameCount = VmMonitor.FrameCount();
    Check(frameCount["path"]!.GetValue<string>() == "/machine/peripheral/gfx" && frameCount["property"]!.GetValue<string>() == "x-frames", "frames are read from the display device the command line makes");
    Check(VmMonitor.CpuPercent(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(1), 8) == 50 && VmMonitor.CpuPercent(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(1), 8) == 100 && VmMonitor.CpuPercent(TimeSpan.FromSeconds(1), TimeSpan.Zero, 8) == null, "processor time counts against the VM's processors, at most all of them");
    var gpuEngines = new[] { ("pid_42_luid_0x00000000_0x0000D1F4_phys_0_eng_0_engtype_3D", 30.0), ("pid_42_luid_0x00000000_0x0000D1F4_phys_0_eng_1_engtype_3D", 25.0), ("pid_42_luid_0x00000000_0x0000D1F4_phys_0_eng_5_engtype_Copy", 70.0), ("pid_420_luid_0x00000000_0x0000D1F4_phys_0_eng_0_engtype_3D", 99.0), ("pid_42_luid_0x00000000_0x0000AAAA_phys_0_eng_0_engtype_3D", 10.0) };
    Check(VmMonitor.GpuPercent(gpuEngines, 42) == 70 && VmMonitor.GpuPercent(gpuEngines.Take(2), 42) == 55 && VmMonitor.GpuPercent(gpuEngines, 7) == null, "GPU use is the busiest engine's, summed over its instances, of this process alone");
    Check(VmMonitor.Rate(100, 160, TimeSpan.FromSeconds(1)) == 60 && VmMonitor.Rate(160, 10, TimeSpan.FromSeconds(1)) == null, "frames a second from two counts, none where the count went back");
    JsonFiles.Write(record, new { format=1, capabilities=new[] { "free-pointer" }, qemu_bytes=new FileInfo(engine.Qemu).Length });
    var keysOff = LaunchPlan.Build(c,engine,temp,"","test");
    Check(c.SystemKeys=="host" && !keysOff.Environment.ContainsKey("REIMS_VGPU_WINDOW_SYSTEM_KEYS"), "the system keys stay Windows's by default");
    Environment.SetEnvironmentVariable("REIMS_VGPU_WINDOW_SYSTEM_KEYS", "focused");
    Check(!keysOff.StartInfo(engine.Qemu,temp).Environment.ContainsKey("REIMS_VGPU_WINDOW_SYSTEM_KEYS"), "Manager's own environment does not give a VM the system keys");
    Environment.SetEnvironmentVariable("REIMS_VGPU_WINDOW_SYSTEM_KEYS", null);
    c.SystemKeys="focused"; Check(!engine.SupportsSystemKeys && LaunchPlan.Build(c,engine,temp,"","test").Environment["REIMS_VGPU_WINDOW_SYSTEM_KEYS"]=="focused", "a runtime that does not know the system keys still starts the VM: it ignores the variable");
    JsonFiles.Write(record, new { format=1, capabilities=new[] { "free-pointer", "full-screen", "super-key", "system-keys" }, qemu_bytes=new FileInfo(engine.Qemu).Length });
    foreach (var mode in new[] { "focused", "fullscreen" })
    {
        c.SystemKeys=mode; c.Validate(); var keysOn = LaunchPlan.Build(c,engine,temp,"","test");
        Check(engine.SupportsSystemKeys && keysOn.Environment["REIMS_VGPU_WINDOW_SYSTEM_KEYS"]==mode && keysOn.StartInfo(engine.Qemu,temp).Environment["REIMS_VGPU_WINDOW_SYSTEM_KEYS"]==mode, "system keys reach the window: " + mode);
    }
    const string mediaKeys = "usb-media-keys,id=mediakeys,bus=xhci.0";
    Check(!LaunchPlan.Build(c,engine,temp,"","test").Arguments.Contains(mediaKeys), "a runtime whose QEMU has no media keys device is not asked for one");
    JsonFiles.Write(record, new { format=1, capabilities=new[] { "free-pointer", "full-screen", "super-key", "system-keys", "media-keys" }, qemu_bytes=new FileInfo(engine.Qemu).Length });
    var withMedia = LaunchPlan.Build(c,engine,temp,"","test").Arguments;
    int tabletAt = withMedia.IndexOf("usb-tablet,id=tablet,bus=xhci.0");
    Check(engine.SupportsMediaKeys && withMedia[tabletAt + 1] == "-device" && withMedia[tabletAt + 2] == mediaKeys, "a VM given the system keys gets the media keys device after the tablet");
    const string trackpad = "usb-weims-trackpad,id=trackpad,bus=xhci.0,port=8";
    Check(new VmConfig(c.ConfigPath, new JsonObject()).TrackpadGestures, "new VMs default to trackpad gestures");
    Check(!c.Data.ContainsKey("trackpad_gestures") && c.TrackpadGestures, "an existing VM without a gesture preference defaults to on");
    c.Save();
    var defaultPad = VmConfig.Load(c.ConfigPath);
    Check(defaultPad.TrackpadGestures && !defaultPad.Data.ContainsKey("trackpad_gestures"), "saving unrelated settings preserves the implicit gesture default");
    Check(!engine.SupportsTrackpadGestures && !withMedia.Contains(trackpad) && LaunchPlan.Build(defaultPad,engine,temp,"","test").Arguments.SequenceEqual(withMedia), "an older runtime keeps the exact pointer and USB layout");
    JsonFiles.Write(record, new { format=1, capabilities=new[] { "free-pointer", "system-keys", "media-keys", "trackpad-gestures" }, qemu_bytes=new FileInfo(engine.Qemu).Length });
    var withPad = LaunchPlan.Build(defaultPad,engine,temp,"","test").Arguments;
    Check(engine.SupportsTrackpadGestures && withPad.Count(a => a == trackpad) == 1 && withPad[withPad.IndexOf(trackpad) - 1] == "-device", "attach one virtual trackpad on a dedicated USB 2 port");
    Check(withPad.Any(a => a.StartsWith("qemu-xhci,") && a.EndsWith(",p2=8,p3=7")) && withPad.Contains(mediaKeys)
        && withPad.Contains("usb-kbd,id=kbd,bus=xhci.0") && withPad.Contains("usb-tablet,id=tablet,bus=xhci.0"), "keep the existing ports, keyboard, tablet and media keys");
    c.SystemKeys = "host"; c.FreePointer = false;
    var padOnly = LaunchPlan.Build(c,engine,temp,"","test").Arguments;
    Check(padOnly.Contains(trackpad) && !padOnly.Contains(mediaKeys), "trackpad routing is independent of system keys and pointer capture");
    c.SystemKeys = "fullscreen"; c.FreePointer = true;
    c.Data["trackpad_gestures"] = "yes";
    Reject(() => c.Validate(), "a trackpad setting that is not a boolean is rejected");
    Check(!c.TrackpadGestures, "malformed trackpad setting reads as off");
    c.Data["trackpad_gestures"] = null;
    Reject(() => c.Validate(), "a null gesture preference is not a missing preference");
    c.TrackpadGestures = false;
    Check(LaunchPlan.Build(c,engine,temp,"","test").Arguments.SequenceEqual(withMedia), "turning gestures off restores the original devices and port count");
    c.Save();
    var disabledPad = VmConfig.Load(c.ConfigPath);
    Check(!disabledPad.TrackpadGestures && !LaunchPlan.Build(disabledPad,engine,temp,"","test").Arguments.Contains(trackpad), "an explicit opt-out persists with a capable runtime");
    disabledPad.TrackpadGestures = true;
    disabledPad.Save();
    Check(LaunchPlan.Build(VmConfig.Load(c.ConfigPath),engine,temp,"","test").Arguments.SequenceEqual(withPad), "turning gestures back on persists across a reload");
    c.SystemKeys="host";
    var withoutMedia = LaunchPlan.Build(c,engine,temp,"","test").Arguments;
    Check(!withoutMedia.Contains(mediaKeys) && withoutMedia.SequenceEqual(withMedia.Where((_, i) => i != tabletAt + 1 && i != tabletAt + 2)), "a VM that keeps the system keys with Windows starts with the devices it had before");
    c.SystemKeys="fullscreen";
    c.Save(); Check(VmConfig.Load(c.ConfigPath).SystemKeys=="fullscreen", "the system keys setting persists");
    c.SystemKeys="always"; Reject(()=>c.Validate(), "an unknown system keys mode is rejected");
    c.SystemKeys="host"; c.Save();
    JsonFiles.Write(record, new { format=1, capabilities=new[] { "free-pointer" }, qemu_bytes=new FileInfo(engine.Qemu).Length });
    File.Delete(record); c.FreePointer=false;
    Check(VmWindow.Find(Environment.ProcessId).Count==0 && VmWindow.Ask(Environment.ProcessId, VmWindow.FullScreen.Toggle)==0, "a process without windows has no display window to ask");
    Reject(()=>VmService.ToggleFullScreen(c), "full screen refused for a VM that is not running");
    // Boot files: a made-up Mac in a config.plist as reims-util writes it, inside a raw image with other bytes around it.
    string Plist(string serial, string picker = "<true/>") => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0"><dict>
        <key>Misc</key><dict><key>Boot</key><dict><key>PickerMode</key><string>Builtin</string><key>ShowPicker</key>{picker}</dict></dict>
        <key>NVRAM</key><dict><key>Add</key><dict><key>7C436110-AB2A-4BBB-A880-FE41995C9F82</key><dict><key>csr-active-config</key><data>/w8AAA==</data></dict></dict></dict>
        <key>PlatformInfo</key><dict><key>Generic</key><dict>
        <key>MLB</key><string>TESTMLB0000000001</string><key>ROM</key><data>ESIzRFVm</data>
        <key>SystemProductName</key><string>iMac20,1</string><key>SystemSerialNumber</key><string>{serial}</string>
        <key>SystemUUID</key><string>00000000-1111-2222-3333-444444444444</string></dict></dict>
        </dict></plist>
        """;
    string Image(string name, params string[] plists) { var p = Path.Combine(temp, name); using var f = File.Create(p); f.Write(new byte[70000]); foreach (var text in plists) { f.Write(Encoding.UTF8.GetBytes(text)); f.Write(new byte[4096]); } return p; }
    var mac = BootImage.Read(Image("boot-a.img", Plist("TESTSERIAL01")));
    Check(mac == new BootSettings("iMac20,1", "TESTSERIAL01", "TESTMLB0000000001", "00000000-1111-2222-3333-444444444444", "112233445566", true, true, true), "Mac identity and boot settings read out of a raw boot image");
    Check(!BootImage.Read(Image("boot-b.img", Plist("TESTSERIAL01", "<false/>"))).ShowPicker, "hidden boot picker is kept hidden");
    Reject(() => BootImage.Read(Image("boot-c.img", Plist("TESTSERIAL01"), Plist("TESTSERIAL02"))), "image holding two configurations refused");
    Check(BootImage.Read(Image("boot-f.img", Plist("TESTSERIAL01") + Plist("TESTSERIAL02")[300..], Plist("TESTSERIAL03")[300..])) == mac, "leftover tail of an earlier configuration is passed over, as in images of 1.2's helper");
    Check(BootImage.Read(Image("boot-g.img", Plist("TESTSERIAL01"), Plist("TESTSERIAL01"))) == mac, "two copies of one configuration present one Mac");
    Reject(() => BootImage.Read(Image("boot-d.img")), "image without a configuration refused");
    Reject(() => BootImage.Read(Image("boot-e.img", Plist("TESTSERIAL01")[..600])), "image with a cut-off configuration refused");
    var renewArgs = BootImage.HelperArguments(engine, "out.img", mac);
    Check(renewArgs.Contains("--no-ovmf") && renewArgs[renewArgs.IndexOf("--serial") + 1] == "TESTSERIAL01" && renewArgs[renewArgs.IndexOf("--rom") + 1] == "112233445566" && renewArgs.Count(a => a == "--add-kext") == 3 && renewArgs.Contains("--disable-sip"), "renewal keeps the Mac, its settings and the firmware, with this runtime's drivers");
    Check(!BootImage.HelperArguments(engine, "out.img").Contains("--serial"), "a new VM gets a Mac of its own");
    // Mac models: another model is another serial number, which reims-util makes; each model's serials are kept beside the image.
    Check(!BootImage.HelperArguments(engine, "out.img", null, MacModel.Default).Contains("--model"), "the iMac is reims-util's own default, which no runtime has to be told");
    var newArgs = BootImage.HelperArguments(engine, "out.img", null, "MacBookPro16,1");
    Check(newArgs[newArgs.IndexOf("--model") + 1] == "MacBookPro16,1" && !newArgs.Contains("--serial"), "a new VM of another model names it and gets a Mac of its own");
    var book = MacModel.Find("macbookpro16,1")!;
    var freshArgs = BootImage.HelperArguments(engine, "out.img", MacModel.As(mac, book, new Dictionary<string, (string, string)>()));
    Check(freshArgs[freshArgs.IndexOf("--model") + 1] == "MacBookPro16,1" && !freshArgs.Contains("--serial") && !freshArgs.Contains("--mlb") && freshArgs[freshArgs.IndexOf("--uuid") + 1] == mac.Uuid && freshArgs[freshArgs.IndexOf("--rom") + 1] == mac.Rom && freshArgs.Contains("--no-ovmf"),
        "a model the VM never was gets new serials, with the UUID, ROM and firmware the VM has");
    var back = MacModel.As(mac, book, new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase) { ["MacBookPro16,1"] = ("BOOKSERIAL01", "BOOKMLB0000000001") });
    var backArgs = BootImage.HelperArguments(engine, "out.img", back);
    Check(backArgs[backArgs.IndexOf("--serial") + 1] == "BOOKSERIAL01" && backArgs[backArgs.IndexOf("--mlb") + 1] == "BOOKMLB0000000001" && back.Uuid == mac.Uuid, "a model the VM was before gets the serials it had");
    string modelImage = Image("boot-m.img", Plist("TESTSERIAL01"));
    Check(MacModel.Kept(modelImage).Count == 0, "no serials are kept beside an image that never changed its model");
    File.WriteAllText(MacModel.KeptFile(modelImage), """{"MacBookPro16,1":{"serial":"BOOKSERIAL01","mlb":"BOOKMLB0000000001"},"iMac20,1":{"serial":""},"other":7}""");
    var keptNow = MacModel.Kept(modelImage);
    Check(keptNow.Count == 1 && keptNow["macbookpro16,1"] == ("BOOKSERIAL01", "BOOKMLB0000000001"), "kept serials are read, and entries that are not whole are passed over");
    File.WriteAllText(MacModel.KeptFile(modelImage), "not json"); Check(MacModel.Kept(modelImage).Count == 0, "a kept file that cannot be read counts as none");
    File.Delete(MacModel.KeptFile(modelImage));
    Reject(() => MacModel.Require(engine, "Mac13,1"), "a model that is no choice is refused");
    Reject(() => MacModel.Require(engine, "MacBookPro16,1"), "the MacBook Pro is refused on a runtime whose reims-util has no table for it");
    Check(MacModel.Require(engine, "imac20,1").Id == "iMac20,1", "the iMac asks nothing of the runtime");
    JsonFiles.Write(record, new { format=1, capabilities=new[] { "mac-models" }, qemu_bytes=new FileInfo(engine.Qemu).Length });
    Check(engine.SupportsMacModels && MacModel.Require(engine, "MacBookPro16,1").Id == "MacBookPro16,1", "runtime record names the Mac models");
    string ownImage = c.OpenCore; c.OpenCore = modelImage;
    Check(!MacModel.Switch(c, engine, "iMac20,1", temp, new Progress<string>(), default).GetAwaiter().GetResult() && !File.Exists(MacModel.KeptFile(modelImage)), "a VM that already is the model is left as it is");
    c.BootSet = VmConfig.OwnBootFiles; Reject(() => MacModel.Switch(c, engine, "MacBookPro16,1", temp, new Progress<string>(), default).GetAwaiter().GetResult(), "boot files of the user's own keep their model");
    c.Data.Remove("boot_set"); c.OpenCore = ownImage; File.Delete(record);
    Reject(() => GuidedSetup.Create("valid", Path.Combine(temp, "guided-model"), null, 200, engine, temp, new Progress<string>(), default, "Mac13,1").GetAwaiter().GetResult(), "guided setup refuses a model that is no choice before downloading");
    Check(BootImage.SetId(engine) == null && !BootImage.Outdated(c, engine), "runtime without guest drivers never calls a VM's boot files outdated");
    Directory.CreateDirectory(Path.Combine(temp, "boot")); File.WriteAllText(Path.Combine(temp, "boot", "set.toml"), "format = 1"); File.WriteAllText(Path.Combine(temp, "boot", "ReimsGraphics.rom"), "rom"); FileAt("reims-util.exe");
    string setId = BootImage.SetId(engine)!;
    Check(c.BootSet == "" && BootImage.Outdated(c, engine), "VM of an earlier version has outdated boot files");
    c.BootSet = setId; Check(!BootImage.Outdated(c, engine), "boot files made for this runtime are current");
    File.WriteAllText(Path.Combine(temp, "boot", "ReimsGraphics.rom"), "rom2"); Check(BootImage.SetId(engine) != setId && BootImage.Outdated(c, engine), "another runtime's drivers or ROM make them outdated");
    c.BootSet = VmConfig.OwnBootFiles; Check(!BootImage.Outdated(c, engine), "boot files of the user's own are never replaced");
    c.Data.Remove("boot_set"); Directory.Delete(Path.Combine(temp, "boot"), true); File.Delete(Path.Combine(temp, "reims-util.exe"));
    c.DisplayMode="invalid"; Reject(()=>c.Validate(), "invalid display policy rejected"); c.DisplayMode="legacy";
    c.QmpPort=c.SshPort; c.Validate(); Check(true, "legacy QMP port value no longer blocks validation"); c.QmpPort=4550;
    c.SshPort=80; Reject(()=>c.Validate(), "privileged SSH port rejected"); c.SshPort=2330;
    c.SshPortInput="invalid"; Reject(()=>c.Validate(), "invalid port text survives navigation and blocks launch"); c.SshPortInput="2330";
    Reject(()=>RecoveryService.ValidateBootImage(c.Disk), "non-bootable raw data rejected");
    c.Recovery=FileAt("BaseSystem.img"); c.RecoveryAttached=true;
    var recovery=LaunchPlan.Build(c,engine,temp,new string('s',64),"test"); Check(recovery.Arguments.Any(a=>a.StartsWith("id=recovery,")&&a.Contains("snapshot=on")), "recovery source protected by temporary write layer");
    c.RecoveryAttached=false; Check(!LaunchPlan.Build(c,engine,temp,new string('s',64),"test").Arguments.Any(a=>a.StartsWith("id=recovery,")), "recovery detach omits disk");
    var req=new RecoveryRequest("test",Path.Combine(temp,"newvm"),FileAt("installer.iso"),200,c.OpenCore,c.FirmwareCode,c.FirmwareVars,c.Rom,4550,2330);
    Reject(()=>RecoveryService.Validate(req), "ISO rejected");
    Reject(()=>RecoveryService.Validate(req with { Image=c.Recovery, Destination=temp }), "existing recovery destination rejected");
    Check((await VmService.State(c)).CanEdit,"no runtime record is stopped");
    using(var occupied=new TcpListener(IPAddress.Loopback,c.SshPort)) { occupied.Start(); Reject(()=>VmService.CheckPorts(c), "port collision rejected"); }
    using(var occupied=new TcpListener(IPAddress.Loopback,c.QmpPort)) { occupied.Start(); VmService.CheckPorts(c); Check(true, "legacy QMP port is not probed"); }
    // Mock QMP interleaves async events before command responses and verifies request IDs.
    // This TCP variant covers a VM that an older version started; new launches use the socket variant below.
    using var server = new TcpListener(IPAddress.Loopback,0); server.Start();
    int port=((IPEndPoint)server.LocalEndpoint).Port;
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    var serve=Task.Run(async()=>{
        using var peer=await server.AcceptTcpClientAsync(timeout.Token); using var r=new StreamReader(peer.GetStream()); using var w=new StreamWriter(peer.GetStream(),new UTF8Encoding(false)){AutoFlush=true};
        await w.WriteLineAsync("{\"QMP\":{\"version\":{}}}");
        for(int i=0;i<3;i++) { var request=JsonNode.Parse((await r.ReadLineAsync(timeout.Token))!)!; await w.WriteLineAsync("{\"event\":\"STOP\"}"); var result=new JsonObject { ["return"]=request["execute"]!.GetValue<string>()=="query-name"?new JsonObject{["name"]="expected"}:new JsonObject(), ["id"]=request["id"]!.DeepClone()}; await w.WriteLineAsync(result.ToJsonString()); }
    });
    using(var q=await QmpClient.Connect(port,timeout.Token)) { await q.VerifyName("expected",timeout.Token); Check(true,"QMP event filtering and response IDs"); bool rejected=false; try { await q.VerifyName("wrong",timeout.Token); } catch(IOException) { rejected=true; } Check(rejected,"QMP rejects wrong VM identity"); }
    await serve;
    using var stalled=new TcpListener(IPAddress.Loopback,0); stalled.Start(); int stalledPort=((IPEndPoint)stalled.LocalEndpoint).Port;
    using var deadline=new CancellationTokenSource(TimeSpan.FromMilliseconds(200)); bool timedOut=false;
    try { using var q=await QmpClient.Connect(stalledPort,deadline.Token); } catch(OperationCanceledException) { timedOut=true; }
    Check(timedOut,"QMP greeting timeout bounded");
    // The same contract over a Unix domain socket. Socket paths are short by necessity, so not under the long test folder.
    string socketPath = Path.Combine(Path.GetTempPath(), "wq-" + Guid.NewGuid().ToString("N")[..8] + ".sock");
    string stalledPath = Path.Combine(Path.GetTempPath(), "wq-" + Guid.NewGuid().ToString("N")[..8] + ".sock");
    try
    {
        using var unixTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var unixServer = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        unixServer.Bind(new UnixDomainSocketEndPoint(socketPath)); unixServer.Listen(1);
        Task ServeUnix(Func<string, JsonNode> reply, int requests) => Task.Run(async () =>
        {
            using var peer = await unixServer.AcceptAsync(unixTimeout.Token); using var ns = new NetworkStream(peer); using var r = new StreamReader(ns); using var w = new StreamWriter(ns, new UTF8Encoding(false)) { AutoFlush = true };
            await w.WriteLineAsync("{\"QMP\":{\"version\":{}}}");
            for (int i = 0; i < requests; i++) { var request = JsonNode.Parse((await r.ReadLineAsync(unixTimeout.Token))!)!; await w.WriteLineAsync("{\"event\":\"STOP\"}"); await w.WriteLineAsync(new JsonObject { ["return"] = reply(request["execute"]!.GetValue<string>()), ["id"] = request["id"]!.DeepClone() }.ToJsonString()); }
        });
        JsonObject Reply(string command) => command == "query-name" ? new JsonObject { ["name"] = "expected" } : command == "query-status" ? new JsonObject { ["status"] = "running" } : new JsonObject();
        var serveUnix = ServeUnix(Reply, 3);
        using (var q = await QmpClient.Connect(socketPath, unixTimeout.Token)) { await q.VerifyName("expected", unixTimeout.Token); Check(true, "QMP over a Unix domain socket"); bool rejected = false; try { await q.VerifyName("wrong", unixTimeout.Token); } catch (IOException) { rejected = true; } Check(rejected, "socket QMP rejects wrong VM identity"); }
        await serveUnix;
        // A runtime record naming a socket is managed over that socket; this test process stands in for QEMU.
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        JsonFiles.Write(c.RuntimePath, new { pid = Environment.ProcessId, executable = Environment.ProcessPath, started_utc = self.StartTime.ToUniversalTime().ToString("o"), qmp_socket = socketPath, qmp_name = "expected" });
        var serveState = ServeUnix(Reply, 3);
        var socketState = await VmService.State(c);
        Check(socketState.Running && !socketState.CanEdit, "runtime record with a socket is managed over that socket");
        await serveState;
        // The monitor reads this process as QEMU, and the frames from the display device over QMP, where the runtime counts them.
        JsonFiles.Write(Path.Combine(temp,"weims-runtime.json"), new { format=1, capabilities=new[] { "free-pointer", "frame-count" }, qemu_bytes=new FileInfo(engine.Qemu).Length });
        Check(engine.SupportsFrameCount, "runtime record names the frame count");
        ulong presented = 1000;
        JsonNode CountingReply(string command) => command == "qom-get" ? JsonValue.Create(presented += 30) : Reply(command);
        using (var monitor = new VmMonitor(c, engine))
        {
            var serveFirst = ServeUnix(CountingReply, 3); var first = await monitor.Read(unixTimeout.Token); await serveFirst;
            var spin = System.Diagnostics.Stopwatch.StartNew(); while (spin.ElapsedMilliseconds < 300) { }
            var serveSecond = ServeUnix(CountingReply, 3); var second = await monitor.Read(unixTimeout.Token); await serveSecond;
            Check(first is { Cpu: null, FramesPerSecond: null, MemoryBytes: > 0 } && first.MemoryLimitBytes == (long)c.MemoryMiB * 1024 * 1024, "a first reading has the memory, and nothing yet to compare processor time or frames with");
            Check(second is { Cpu: > 0 and <= 100, FramesPerSecond: > 0 }, "the next reading has processor time and frames a second");
        }
        JsonFiles.Write(Path.Combine(temp,"weims-runtime.json"), new { format=1, capabilities=new[] { "free-pointer" }, qemu_bytes=new FileInfo(engine.Qemu).Length });
        File.Delete(c.RuntimePath);
        using (var stalledUnix = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            stalledUnix.Bind(new UnixDomainSocketEndPoint(stalledPath)); stalledUnix.Listen(1);
            using var unixDeadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(200)); bool unixTimedOut = false;
            try { using var q = await QmpClient.Connect(stalledPath, unixDeadline.Token); } catch (OperationCanceledException) { unixTimedOut = true; }
            Check(unixTimedOut, "socket QMP greeting timeout bounded");
        }
        // Nobody listens on that path any more. The real leftover-file case after a hard kill is in the integration tests.
        bool refused = false; var refusedTimer = System.Diagnostics.Stopwatch.StartNew();
        try { using var q = await QmpClient.Connect(stalledPath, unixTimeout.Token); } catch (SocketException) { refused = true; }
        Check(refused && refusedTimer.ElapsedMilliseconds < 2000, "socket path with nobody listening fails fast");
    }
    finally { File.Delete(socketPath); File.Delete(stalledPath); }
    // Downloaded archives must be verified before creating any extracted files.
    string zip = Path.Combine(temp, "runtime.zip");
    using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
    using (var writer = new StreamWriter(archive.CreateEntry("bin/test.txt").Open())) writer.Write("verified");
    string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(zip)));
    string extract = Path.Combine(temp, "extracted");
    Reject(() => EnvironmentSetup.ExtractVerified(zip, extract, new string('0', 64), default), "wrong package checksum rejected");
    Check(!Directory.Exists(extract), "checksum failure creates no extracted directory");
    EnvironmentSetup.ExtractVerified(zip, extract, hash, default);
    Check(File.ReadAllText(Path.Combine(extract, "bin/test.txt")) == "verified", "verified archive extracts successfully");
    Reject(() => EnvironmentSetup.ExtractVerified(zip, extract, hash, default), "existing extraction directory is never overwritten");
    using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
    Reject(() => EnvironmentSetup.ExtractVerified(zip, Path.Combine(temp, "cancelled"), hash, cancelled.Token), "cancelled extraction stops");
    Check(!Directory.Exists(Path.Combine(temp, "cancelled")), "cancel before extraction leaves destination untouched");
    foreach (string unsafeName in new[] { "../escape.txt", "..\\escape.txt", "C:/escape.txt", "safe.txt:stream" })
    {
        string badZip = Path.Combine(temp, Guid.NewGuid() + ".zip");
        using (var archive = System.IO.Compression.ZipFile.Open(badZip, System.IO.Compression.ZipArchiveMode.Create)) archive.CreateEntry(unsafeName);
        string badHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(badZip)));
        Reject(() => EnvironmentSetup.ExtractVerified(badZip, Path.Combine(temp, Guid.NewGuid().ToString()), badHash, default), "unsafe ZIP path rejected: " + unsafeName);
    }
    Text.Chinese = false; Check(c.Summary.Contains("cores"), "English model summary");
    Text.Chinese = true; Check(c.Summary.Contains("核"), "Chinese model summary");
    Text.Current = Language.Japanese; Check(!c.Summary.Contains("核") && !c.Summary.Contains("cores") && !Text.Chinese, "Japanese model summary");
    Check(Text.Parse("ja") == Language.Japanese && Text.Parse("zh-CN") == Language.Chinese && Text.Parse("en") == Language.English && Text.Parse(null) == Language.English && Text.Parse("fr") == Language.English
        && Text.Code(Language.Japanese) == "ja" && Text.Code(Language.Chinese) == "zh-CN" && Text.Code(Language.English) == "en", "language settings values map both ways");
    Check(Text.Get("中", "en", "日") == "日", "a text is given in Japanese while Japanese is chosen");
    Text.Chinese = true;
    var payload = File.ReadAllBytes(zip);
    using var transport = new HttpClient(new PackageHandler(payload));
    var package = new SetupPackage("fixture-1.0", "https://github.com/test/fixture.zip", hash, payload.Length);
    string installRoot = Path.Combine(temp,"installs"); Directory.CreateDirectory(installRoot);
    var progress = new Progress<string>();
    string installed = await EnvironmentSetup.InstallPackage(package, installRoot, progress, default, transport);
    Check(File.ReadAllText(Path.Combine(installed,"bin/test.txt")) == "verified", "download pipeline validates and publishes package");
    string repaired = await EnvironmentSetup.InstallPackage(package, installRoot, progress, default, transport);
    Check(repaired != installed && Directory.Exists(installed), "retry preserves previous installation");
    bool oversized = false;
    try { await EnvironmentSetup.InstallPackage(package with { MaxBytes = 1 }, installRoot, progress, default, transport); } catch(IOException) { oversized = true; }
    Check(oversized && Directory.GetDirectories(installRoot).Length == 2, "oversized download rejected and staging cleaned");
    bool corrupt = false;
    try { await EnvironmentSetup.InstallPackage(package with { Sha256 = new string('0',64) }, installRoot, progress, default, transport); } catch(InvalidDataException) { corrupt = true; }
    Check(corrupt && Directory.GetDirectories(installRoot).Length == 2, "corrupt download does not publish or overwrite");
    // An offline test build must use its own archive, even if a server could supply valid bytes.
    var bundled = package with { Version = "weims-runtime-fixture-" + Guid.NewGuid().ToString("N"), Url = "bundled:runtime" };
    string localZip = Path.Combine(AppContext.BaseDirectory, bundled.Version + "-win-x64.zip");
    string localRoot = Path.Combine(temp, "offline");
    using var offline = new HttpClient(new PackageHandler([]));
    File.Copy(zip, localZip);
    try
    {
        var prepared = await EnvironmentSetup.InstallPackage(bundled, localRoot, progress, default, offline);
        Check(File.ReadAllText(Path.Combine(prepared, "bin/test.txt")) == "verified" && File.Exists(localZip), "bundled runtime installs offline and preserves the ZIP");
        async Task RefuseBundle(SetupPackage invalid, string name)
        {
            bool refused = false;
            try { await EnvironmentSetup.InstallPackage(invalid, localRoot, progress, default, transport); }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { refused = true; }
            Check(refused && Directory.GetFileSystemEntries(localRoot).SequenceEqual([prepared]), name);
        }
        await RefuseBundle(bundled with { MaxBytes = 1 }, "bundled runtime respects the size limit");
        await RefuseBundle(bundled with { Sha256 = new string('0', 64) }, "bundled runtime requires the expected hash");
        await RefuseBundle(bundled with { Version = "../escape" }, "the bundle name cannot supply a path");
        await RefuseBundle(bundled with { Url = new Uri(localZip).AbsoluteUri }, "a file URL is not a bundled runtime");
        await RefuseBundle(bundled with { Url = "bundled:../runtime.zip" }, "bundled URLs cannot supply a path");
        File.Delete(localZip);
        await RefuseBundle(bundled, "a missing bundle never falls back to the network");
    }
    finally { File.Delete(localZip); }
    string profile = Path.Combine(temp, "profile"), managed = Path.Combine(profile, "runtimes"), installId = new string('a', 32);
    EngineSettings RuntimeAt(string folder) => new() { Qemu = Path.Combine(folder, "qemu-system-x86_64.exe"), RuntimeBin = folder };
    Check(EnvironmentSetup.RuntimeOutdated(RuntimeAt(Path.Combine(managed, "weims-runtime-1.1.0-pre.1-" + installId)), profile, "weims-runtime-1.1.2"), "managed runtime of another version than the catalog's is outdated");
    Check(!EnvironmentSetup.RuntimeOutdated(RuntimeAt(Path.Combine(managed, "weims-runtime-1.1.2-" + installId)), profile, "weims-runtime-1.1.2"), "managed runtime of the catalog's version is current");
    Check(EnvironmentSetup.RuntimeOutdated(RuntimeAt(Path.Combine(managed.ToUpperInvariant(), "weims-runtime-1.0-" + installId)), profile + Path.DirectorySeparatorChar, "weims-runtime-1.1.2"), "letter case and a trailing separator do not hide a managed runtime");
    Check(!EnvironmentSetup.RuntimeOutdated(RuntimeAt(Path.Combine(temp, "custom", "weims-runtime-1.0-" + installId)), profile, "weims-runtime-1.1.2"), "runtime outside the managed folder is never outdated");
    Check(!EnvironmentSetup.RuntimeOutdated(RuntimeAt(Path.Combine(managed, "my-own-build")), profile, "weims-runtime-1.1.2"), "folder without an install id is not a managed runtime");
    Check(!EnvironmentSetup.RuntimeOutdated(RuntimeAt(Path.Combine(managed, "weims-runtime-1.0-" + installId, "bin")), profile, "weims-runtime-1.1.2"), "runtime nested deeper in the managed folder is not a managed runtime");
    Check(!EnvironmentSetup.RuntimeOutdated(new EngineSettings(), profile, "weims-runtime-1.1.2"), "empty runtime settings are not outdated");
    var must = new SetupPackage("weims-runtime-1.1.2", "https://example.invalid/r.zip", new string('0', 64), 1, Required: true);
    Check(EnvironmentSetup.RuntimeUpdateRequired(RuntimeAt(Path.Combine(managed, "weims-runtime-1.1.0-pre.1-" + installId)), profile, must), "an older managed runtime must be replaced when the catalog requires its own");
    Check(!EnvironmentSetup.RuntimeUpdateRequired(RuntimeAt(Path.Combine(managed, "weims-runtime-1.1.0-pre.1-" + installId)), profile, must with { Required = false }), "an older managed runtime may stay when the catalog does not require its own");
    Check(!EnvironmentSetup.RuntimeUpdateRequired(RuntimeAt(Path.Combine(managed, "weims-runtime-1.1.2-" + installId)), profile, must), "the catalog's own runtime needs no replacement");
    Check(!EnvironmentSetup.RuntimeUpdateRequired(RuntimeAt(Path.Combine(temp, "custom", "weims-runtime-1.0-" + installId)), profile, must), "a runtime the user chose is never required to change");
    Check(System.Text.Json.JsonSerializer.Deserialize<SetupPackage>("{\"Version\":\"v\",\"Url\":\"u\",\"Sha256\":\"s\",\"MaxBytes\":1}")!.Required == false, "a catalog entry without the flag is not required");
    // ---- USB passthrough: what is offered, how a device is named, what a session says ----
    HostUsbDevice Usb(string id, ushort vendor, ushort product, string service, string cls, byte code) => new(id, vendor, product, "Test", "", service, "", [cls], [code], true, true);
    var uas = Usb(@"USB\VID_0BDA&PID_9210\A1", 0x0bda, 0x9210, "UASPStor", "DiskDrive", 0x08);
    var bot = Usb(@"USB\VID_346D&PID_5678\B1", 0x346d, 0x5678, "USBSTOR", "DiskDrive", 0x08);
    var phone = Usb(@"USB\VID_05AC&PID_12A8\C1", 0x05ac, 0x12a8, "usbccgp", "WPD", 0x06);
    Check(uas.Refusal != null && bot.Refusal == null && phone.Refusal == null, "a USB 3 UAS disk is not offered as itself; a bulk-only stick and an iPhone are");
    var keyboard = Usb(@"USB\VID_046D&PID_C31C\K1", 0x046d, 0xc31c, "HidUsb", "Keyboard", 0x03);
    var hub = Usb(@"USB\VID_05E3&PID_0610\H1", 0x05e3, 0x0610, "USBHUB3", "USB", 0x09);
    Check(uas.Offered && uas.CanBeDisk && !uas.CanBeUsb && uas.DefaultMode == UsbSessionState.ModeDisk && uas.RefusalFor(UsbSessionState.ModeDisk) == null && uas.NotOffered == null,
        "C1 a UAS disk is offered, as a disk only");
    Check(bot.CanBeDisk && bot.CanBeUsb && bot.DefaultMode == UsbSessionState.ModeDisk, "C1 a bulk-only stick can be given both ways, as a disk by default");
    Check(!phone.CanBeDisk && phone.CanBeUsb && phone.DefaultMode == UsbSessionState.ModeUsb && phone.DiskRefusal != null, "C1 a device that is not storage is given as itself only");
    Check(!keyboard.Offered && keyboard.NotOffered != null && !hub.Offered && hub.NotOffered != null && keyboard.DiskRefusal != null && hub.DiskRefusal != null, "C1 keyboards and hubs are offered neither way");
    var twin = Usb(@"USB\VID_346D&PID_5678\B2", 0x346d, 0x5678, "USBSTOR", "DiskDrive", 0x08);
    Check(UsbSessions.ShortId(bot).Length == 8 && UsbSessions.ShortId(bot) != UsbSessions.ShortId(twin) && !UsbSessions.ShortId(bot).Contains("B1"),
        "a device's short name is eight hex digits from its instance ID, different for two of the same model, and not its serial number");
    Check(UsbSessions.Find([bot, phone], "05ac:12a8") == phone && UsbSessions.Find([bot, twin], UsbSessions.ShortId(twin).ToUpperInvariant()) == twin,
        "a device is found by vendor:product where it is the only one, or by its short name in any case");
    bool ambiguous = false; try { UsbSessions.Find([bot, twin], "346d:5678"); } catch (ArgumentException) { ambiguous = true; }
    Check(ambiguous, "two devices of one model are not taken for one another: vendor:product is refused for them");
    var reasons = new[] { UsbSessionState.Detached, UsbSessionState.VmEnded, UsbSessionState.Unplugged, UsbSessionState.Declined, UsbSessionState.Refused, UsbSessionState.ForeignDriver,
        UsbSessionState.BadDriver, UsbSessionState.DiskInUse, UsbSessionState.NotRestored, UsbSessionState.NoRedirection,
        UsbSessionState.NoMedium, UsbSessionState.SeveralDisks, UsbSessionState.SystemDisk, UsbSessionState.VmFiles, UsbSessionState.NoDiskSupport, UsbSessionState.HelperEnded };
    var shown = new List<string>();
    foreach (var language in new[] { Language.Chinese, Language.English, Language.Japanese })
    {
        Text.Current = language;
        foreach (var reason in reasons) shown.Add(UsbSessions.Describe(new UsbSessionState(0, bot.InstanceId, bot.Ids, "Test", 0, UsbSessionState.Ended, reason, "detail in English", DateTime.UtcNow)));
    }
    Text.Current = Language.English;
    Check(shown.Distinct().Count() == shown.Count && shown.All(t => t != "detail in English"), "C3 every reason a session ends for has its own text in each of the three languages, the disk reasons too");
    var diskTexts = new List<string>();
    foreach (var language in new[] { Language.Chinese, Language.English, Language.Japanese })
    {
        Text.Current = language;
        foreach (var (state, reason) in new[] { (UsbSessionState.Ended, UsbSessionState.VmEnded), (UsbSessionState.Failed, UsbSessionState.DiskInUse), (UsbSessionState.Failed, UsbSessionState.NotRestored), (UsbSessionState.Connected, ""), (UsbSessionState.Preparing, "") })
        {
            string asDisk = UsbSessions.Describe(new UsbSessionState(0, bot.InstanceId, bot.Ids, "Test", 0, state, reason, "", DateTime.UtcNow, UsbSessionState.ModeDisk));
            string asUsb = UsbSessions.Describe(new UsbSessionState(0, bot.InstanceId, bot.Ids, "Test", 0, state, reason, "", DateTime.UtcNow));
            if (asDisk != asUsb) diskTexts.Add(asDisk);
        }
    }
    Text.Current = Language.English;
    Check(diskTexts.Count == 15 && diskTexts.Distinct().Count() == 15, "C3 a disk session says in each language that a disk was given, is being let go of, is back or is in use, apart from a device session's words");
    Check(UsbSessions.Describe(new UsbSessionState(0, bot.InstanceId, bot.Ids, "Test", 0, UsbSessionState.Failed, UsbSessionState.Error, "what happened", DateTime.UtcNow)) == "what happened",
        "an error without a reason of its own shows its detail");
    var now = DateTime.UtcNow;
    Check(new UsbSessionState(0, "", "", "", Environment.ProcessId, UsbSessionState.Connected, "", "", now).Alive(now)
        && !new UsbSessionState(0, "", "", "", Environment.ProcessId, UsbSessionState.Connected, "", "", now - TimeSpan.FromSeconds(30)).Alive(now)
        && !new UsbSessionState(0, "", "", "", Environment.ProcessId, UsbSessionState.Ended, "", "", now).Alive(now),
        "a session is live while its state is fresh and not over");
    var usbVm = new VmConfig(Path.Combine(temp, "usb-vm", "state", "config.json"), new System.Text.Json.Nodes.JsonObject());
    Directory.CreateDirectory(Path.GetDirectoryName(usbVm.ConfigPath)!);
    File.WriteAllText(UsbSessions.StatePath(usbVm, 1), System.Text.Json.JsonSerializer.Serialize(new UsbSessionState(1, phone.InstanceId, phone.Ids, "Test", Environment.ProcessId, UsbSessionState.Connected, "", "", DateTime.UtcNow)));
    File.WriteAllText(UsbSessions.StatePath(usbVm, 2), System.Text.Json.JsonSerializer.Serialize(new UsbSessionState(2, bot.InstanceId, bot.Ids, "Test", Environment.ProcessId, UsbSessionState.Ended, UsbSessionState.Detached, "", DateTime.UtcNow)));
    Check(UsbSessions.Active(usbVm).Single().Port == 1 && UsbSessions.Last(usbVm).Count == 2, "a VM's live sessions are told apart from the ones that ended");
    bool twice = false; try { UsbSessions.Attach(usbVm, phone); } catch (InvalidOperationException) { twice = true; }
    bool uasRefused = false; try { UsbSessions.Attach(usbVm, uas, UsbSessionState.ModeUsb); } catch (InvalidOperationException) { uasRefused = true; }
    bool phoneAsDisk = false; try { UsbSessions.Attach(usbVm, twin with { InstanceId = @"USB\VID_05AC&PID_12A8\C9", Classes = ["WPD"], InterfaceClasses = [0x06] }, UsbSessionState.ModeDisk); } catch (InvalidOperationException) { phoneAsDisk = true; }
    Check(twice && uasRefused && phoneAsDisk, "a device the VM has already, and one asked for a way it is not offered (a UAS disk as itself, a phone as a disk), are not given");
    // ---- C2: the state file's mode; files from before disks could be given read as USB ----
    var diskState = new UsbSessionState(3, bot.InstanceId, bot.Ids, "Test", Environment.ProcessId, UsbSessionState.Connected, "", "", DateTime.UtcNow, UsbSessionState.ModeDisk);
    var written = System.Text.Json.JsonSerializer.Serialize(diskState);
    var old = System.Text.Json.Nodes.JsonNode.Parse(written)!.AsObject(); old.Remove("Mode");
    var readOld = System.Text.Json.JsonSerializer.Deserialize<UsbSessionState>(old.ToJsonString())!;
    Check(System.Text.Json.JsonSerializer.Deserialize<UsbSessionState>(written)!.Mode == UsbSessionState.ModeDisk && readOld.Mode == UsbSessionState.ModeUsb && !readOld.IsDisk,
        "C2 a session's mode is kept in its state file; a file without one reads as a USB device");
    // ---- C4: the four ports are shared by both ways ----
    File.WriteAllText(UsbSessions.StatePath(usbVm, 0), System.Text.Json.JsonSerializer.Serialize(new UsbSessionState(0, uas.InstanceId, uas.Ids, "Test", Environment.ProcessId, UsbSessionState.Connected, "", "", DateTime.UtcNow, UsbSessionState.ModeDisk)));
    File.WriteAllText(UsbSessions.StatePath(usbVm, 2), System.Text.Json.JsonSerializer.Serialize(new UsbSessionState(2, twin.InstanceId, twin.Ids, "Test", Environment.ProcessId, UsbSessionState.Connected, "", "", DateTime.UtcNow)));
    File.WriteAllText(UsbSessions.StatePath(usbVm, 3), written);
    bool full = false; try { UsbSessions.Attach(usbVm, keyboard with { InstanceId = @"USB\VID_1111&PID_2222\S5", Classes = ["DiskDrive"], InterfaceClasses = [0x08], Service = "USBSTOR" }); } catch (InvalidOperationException e) { full = e.Message.Contains("4"); }
    Check(UsbSessions.Active(usbVm).Count == 4 && full, "C4 with four devices given, two as disks and two as themselves, a fifth is refused");
    File.Delete(UsbSessions.StatePath(usbVm, 0)); File.Delete(UsbSessions.StatePath(usbVm, 3));
    File.WriteAllText(UsbSessions.StatePath(usbVm, 2), System.Text.Json.JsonSerializer.Serialize(new UsbSessionState(2, bot.InstanceId, bot.Ids, "Test", Environment.ProcessId, UsbSessionState.Ended, UsbSessionState.Detached, "", DateTime.UtcNow)));
    // ---- C5: usb-attach --as and --read-only ----
    string Parsed(string? asked, HostUsbDevice d, bool ro) { try { return UsbSessions.ParseMode(asked, d, ro); } catch (ArgumentException) { return "refused"; } }
    Check(Parsed(null, bot, false) == "disk" && Parsed(null, phone, false) == "usb" && Parsed(null, uas, true) == "disk" && Parsed("usb", bot, false) == "usb" && Parsed("disk", bot, true) == "disk",
        "C5 --as defaults to the device's own way, takes disk or usb where the device can be given so, and --read-only with a disk");
    Check(Parsed("usb", uas, false) == "refused" && Parsed("disk", phone, false) == "refused" && Parsed("floppy", bot, false) == "refused" && Parsed("usb", bot, true) == "refused" && Parsed(null, phone, true) == "refused" && Parsed("disk", keyboard, false) == "refused",
        "C5 --as for a way the device is not given, an unknown word, and --read-only for a device given as itself are refused");
    UsbSessions.Detach(usbVm, 1);
    Check(File.Exists(UsbSessions.StopPath(usbVm, 1)), "taking a device back asks its forwarder through a file beside the VM's state");
    Console.WriteLine($"{passed} contract checks passed.");
}
finally { Directory.Delete(temp,true); }

sealed class PackageHandler(byte[] payload) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) });
}
