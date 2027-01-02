// SPDX-License-Identifier: GPL-2.0-or-later
using System.Text.Json;
using Weims.Core;

try
{
    if (args.Length == 0 || args[0] is "--help" or "help")
    {
        Console.WriteLine("Weims 2.0.0 — Windows x64\n\nWeims.Cli setup [--data-dir PATH]\nWeims.Cli create --destination PATH [--name macOS-Tahoe] [--disk-gib 200] [--macos 26|15|14|13|12|11] [--recovery BaseSystem.dmg|.img] [--network true|false] [--model iMac20,1|MacBookPro16,1]\n  Without --recovery, download a recovery image from Apple (default Tahoe). Intel versions: tahoe, sequoia, sonoma, ventura, monterey, big-sur. Without --model, the VM is an iMac.\nWeims.Cli model --config PATH [--model iMac20,1|MacBookPro16,1] (shows which Mac the VM presents to macOS, or changes it while the VM is stopped; another model has another serial number, so Apple's services see another computer, and each model keeps its own)\nWeims.Cli start --config PATH\nWeims.Cli status --config PATH\nWeims.Cli shutdown --config PATH\nWeims.Cli shutdown-now --config PATH (macOS shuts down at once, without asking about unsaved documents; for a macOS that does not answer shutdown, as in Setup Assistant; after a runtime update it works from the VM's second start)\nWeims.Cli stop --config PATH (only for a VM started by 1.1.0 or older, after guest shutdown)\nWeims.Cli tools-enable|tools-disable --config PATH (Guest Tools: clipboard sharing with macOS; off by default)\nWeims.Cli tools-status --config PATH\nWeims.Cli tools-install --config PATH (puts the Guest Tools install disk into the running VM; installing from it pairs without input)\nWeims.Cli tools-pair --config PATH (pairs with Weims Guest Tools in macOS: both show a four-digit number to compare)\nWeims.Cli tools-reset-pairing --config PATH\nWeims.Cli tools-share --config PATH --folder PATH [--name NAME] [--access write|read] (shares a Windows folder with macOS, where Guest Tools mounts it; an existing name is replaced)\nWeims.Cli tools-unshare --config PATH --name NAME\nWeims.Cli tools-upload-limit --config PATH --mib N (most the guest may send to this PC, in MiB per second; 0, the default, for no limit)\nWeims.Cli usb-list [--config PATH] (this PC's USB devices with their short names, and which a running VM has)\nWeims.Cli usb-attach --config PATH --device NAME [--as disk|usb] [--read-only] (gives a USB device to the running VM until usb-detach or the VM's end; NAME is the short name usb-list shows, or vendor:product; a storage device is given as a disk unless --as usb: Windows keeps its own driver and macOS sees a virtual USB disk with the same contents; a USB 3 UAS disk only as a disk; --read-only only as a disk; Windows asks once for an administrator; at most 4 devices a VM)\nWeims.Cli usb-detach --config PATH --device NAME (gives the device back to Windows)\nWeims.Cli usb-repair (puts Windows' drivers back where a USB session did not end, as after a crash; Windows asks for an administrator)\nAll commands accept --data-dir PATH (same preferences as Manager).\nShutdown asks macOS to quit all apps and shut down; it asks about unsaved documents first. QEMU exits when the guest has powered off.");
        Console.WriteLine(Arm64Control.Help);
        return 0;
    }
    string command = args[0];
    if (command == "arm64")
    {
        if (args.Length == 1 || args[1] is "help" or "--help") { Console.WriteLine(Arm64Control.Help); return 0; }
        bool statusOnly = args[1] == "status";
        // Validate the same target options as shutdown. Status never executes that command.
        var plan = Arm64Control.Plan(statusOnly ? ["shutdown", ..args[2..]] : args[1..], AppContext.BaseDirectory);
        var profile = Directory.GetParent(plan.Environment["XDG_CONFIG_HOME"]!)!.Parent!.FullName;
        var arm = new Arm64Machines(plan.WorkingDirectory, profile);
        if (statusOnly || args[1] is "start" or "tools-install")
        {
            var guest = await arm.Find(plan.ArgumentList[1]);
            if (statusOnly)
            {
                var vm = Arm64Machines.Project(guest);
                Console.WriteLine($"{guest.Name} · ARM64 · {guest.State} · {guest.Accelerator ?? "auto"}");
                Console.WriteLine("Config: " + vm.ConfigPath);
                Console.WriteLine($"Requested vCPUs: {vm.Cpus}  Rootstock limit: {vm.RootstockCpuLimit} " +
                    (vm.RootstockCpuLimit == 8 ? "(default host share)" : "(experimental)"));
                Console.WriteLine(await Arm64Control.RuntimeSummary(plan, guest.Dir));
                var recent = VmDiagnostics.Recent(Path.Combine(guest.Dir, "logs"), true);
                if (recent.Length > 0) Console.WriteLine(recent);
                Console.WriteLine($"Network: {vm.NetworkEnabled}  Audio: {vm.AudioEnabled}  Guest Tools: {vm.IntegrationEnabled}");
            }
            else if (args[1] == "start")
            {
                var started = await arm.Start(Arm64Machines.Project(guest));
                Console.WriteLine(started.Accelerator == "tcg" ? "Running on TCG. Check WHP, the monitor and runtime log."
                    : $"Running: {started.Accelerator}");
            }
            else Console.WriteLine(await arm.Install(guest) ? "Inserted the Guest Tools pairing disk." : "Inserted Files for offline installation.");
            return 0;
        }
        using var guard = args[1] is "set" or "shutdown" ? await Arm64Control.GuardTarget(plan) : null;
        using var controller = System.Diagnostics.Process.Start(plan) ?? throw new IOException("Cannot start reims-ctl.");
        await controller.WaitForExitAsync();
        if (controller.ExitCode == 0 && args[1] is "create" or "set")
        {
            var name = plan.ArgumentList[1];
            if (args[1] == "create") Console.WriteLine("Config: " + (await arm.Initialize(name)).ConfigPath);
            else Arm64Machines.Project(await arm.Find(name)).Save();
        }
        return controller.ExitCode;
    }
    if (command is not ("setup" or "create" or "model" or "start" or "status" or "shutdown" or "shutdown-now" or "stop" or "tools-enable" or "tools-disable" or "tools-status" or "tools-install" or "tools-pair" or "tools-reset-pairing" or "tools-share" or "tools-unshare" or "tools-upload-limit" or "usb-list" or "usb-attach" or "usb-detach" or "usb-repair")) throw new ArgumentException("Unknown command. Use --help.");
    // The one option without a value.
    bool readOnly = args.Contains("--read-only");
    if (readOnly) args = [.. args.Where(a => a != "--read-only")];
    var options = new Dictionary<string,string>();
    for (int i = 1; i < args.Length; i += 2)
    {
        if (i + 1 == args.Length || !new[] { "--data-dir", "--destination", "--name", "--disk-gib", "--recovery", "--macos", "--network", "--config", "--display-mode", "--folder", "--access", "--mib", "--model", "--device", "--as" }.Contains(args[i]) || !options.TryAdd(args[i], args[i + 1]))
            throw new ArgumentException("Invalid or duplicate option. Use --help.");
    }
    string Required(string key) => options.TryGetValue(key, out var value) ? value : throw new ArgumentException("Required: " + key);
    string data = ProfileDirectory.Resolve(options.GetValueOrDefault("--data-dir"), AppContext.BaseDirectory);
    Directory.CreateDirectory(data);
    string engineFile = Path.Combine(data, "engine.json");
    var engine = File.Exists(engineFile) ? JsonSerializer.Deserialize<EngineSettings>(File.ReadAllText(engineFile))! : new EngineSettings();
    using var cancel = new CancellationTokenSource(); Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
    var progress = new ConsoleProgress();
    if (command == "setup")
    {
        var prepared = await EnvironmentSetup.Prepare(data, progress, cancel.Token);
        if (!GuidedSetup.Available(prepared)) throw new IOException("Incomplete runtime.");
        JsonFiles.Write(engineFile, prepared); Console.WriteLine("Runtime ready.");
    }
    else if (command == "create")
    {
        var release = GuidedSetup.RecoveryVersion(options.GetValueOrDefault("--macos", "26"));
        var network = bool.Parse(options.GetValueOrDefault("--network", "true"));
        var c = await GuidedSetup.Create(options.GetValueOrDefault("--name", "macOS-" + release.Name.Replace(" ", "")), Path.GetFullPath(Required("--destination")), options.GetValueOrDefault("--recovery"), int.Parse(options.GetValueOrDefault("--disk-gib", "200")), engine, data, progress, cancel.Token, options.GetValueOrDefault("--model"), release.Slug, network);
        var library = Path.Combine(data, "library.json"); var paths = File.Exists(library) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(library))! : [];
        if (!paths.Contains(c.ConfigPath)) paths.Add(c.ConfigPath); JsonFiles.Write(library, paths);
        Console.WriteLine("Ready: " + c.ConfigPath);
    }
    else if (command == "usb-repair")
    {
        if (!UsbSessions.RepairPending()) Console.WriteLine("Nothing to repair: every USB session ended cleanly.");
        else Console.WriteLine(UsbSessions.Repair() ? "Windows' drivers are back for every device." : "Not everything could be put back. Plug the device in again in its usual mode, then run usb-repair again.");
    }
    else if (command == "usb-list" && !options.ContainsKey("--config"))
    {
        foreach (var d in UsbHost.List()) Console.WriteLine(UsbLine(d, null));
        if (UsbSessions.RepairPending()) Console.WriteLine("A USB session did not end cleanly; run usb-repair.");
    }
    else
    {
        var c = VmConfig.Load(Required("--config"));
        if (c.IsArm64)
        {
            if (command == "model") throw new ArgumentException("Mac model selection is for Intel VMs.");
            var arm = new Arm64Machines(engine.RuntimeBin, data);
            var guest = await arm.Find(c.Name);
            if (!c.ConfigPath.Equals(Arm64Machines.Sidecar(guest.Dir), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("This ARM64 VM belongs to another profile. Pass its --data-dir.");
            c = await arm.Resolve(guest);
            if (command == "start")
            {
                Console.WriteLine("Running: " + (await arm.Start(c)).Accelerator);
                return 0;
            }
        }
        if (command == "start" && (EnvironmentSetup.RuntimeUpdateRequired(engine, data) || await EnvironmentSetup.RuntimeIncompatible(engine, cancel.Token))) throw new InvalidOperationException(EnvironmentSetup.RuntimeUpdateRequiredText() + " Run: Weims.Cli setup");
        if (command == "start" && EnvironmentSetup.RuntimeOutdated(engine, data)) Console.Error.WriteLine("This version comes with a newer runtime than the installed one. Run: Weims.Cli setup");
        if (command == "start")
        {
            // --display-mode is accepted for command lines written for earlier versions; it no longer changes anything.
            if (options.TryGetValue("--display-mode", out var mode)) c.DisplayMode = mode;
            await VmService.RequireStopped(c);
            await BootImage.EnsureCurrent(c, engine, data, progress, cancel.Token);
            Console.WriteLine("Logs: " + await VmService.Start(c, engine, "", Path.Combine(AppContext.BaseDirectory, "launch-vm.ps1")));
        }
        else if (command == "model")
        {
            if (options.TryGetValue("--model", out var model))
            {
                await VmService.RequireStopped(c);
                bool changed = await MacModel.Switch(c, engine, model, data, progress, cancel.Token);
                Console.WriteLine(changed ? "Done. At the next start macOS sees: " + MacModel.Find(model)!.English + "." : "The Mac model already is " + MacModel.Find(model)!.English + ".");
            }
            else
            {
                string now = BootImage.Read(c.OpenCore).Model;
                Console.WriteLine("Mac model: " + (MacModel.Find(now) is { } known ? $"{known.Id}, {known.English}" : now));
                Console.WriteLine("To choose from: " + string.Join("; ", MacModel.Choices.Select(m => $"{m.Id}, {m.English}")));
            }
        }
        else if (command == "status")
        {
            var state = await VmService.State(c); Console.WriteLine(state.Label);
            var logDir = VmService.Runtime(c)?["run_directory"]?.GetValue<string>() ?? Path.Combine(c.DirectoryPath, "logs");
            var recent = VmDiagnostics.Recent(logDir, c.IsArm64);
            if (recent.Length > 0) Console.WriteLine(recent);
            // Looking at the state is also what brings a missing broker back; there is no resident supervisor.
            if (c.IntegrationEnabled)
            {
                var broker = Integration.Supervise(c, state.Running);
                Console.WriteLine(broker.Label);
                // The same goes for an install disk the guest is done with: whoever looks, unplugs it.
                if (await InstallMedia.Collect(c, broker, cancel.Token)) Console.WriteLine("The Guest Tools install disk was removed from the VM.");
            }
        }
        else if (command is "tools-enable" or "tools-disable")
        {
            c.IntegrationEnabled = command == "tools-enable"; c.Save();
            bool running = (await VmService.State(c)).Running;
            if (c.IntegrationEnabled) { Integration.Supervise(c, running); Console.WriteLine("Guest Tools integration is on." + (running ? " Starting it for the running VM." : " It starts with the VM.")); }
            else { if (running) try { await Integration.Command(c, "stop"); } catch (IOException) { } Console.WriteLine("Guest Tools integration is off."); }
        }
        else if (command == "tools-status")
        {
            var broker = Integration.Supervise(c, (await VmService.State(c)).Running);
            Console.WriteLine(c.IntegrationEnabled ? broker.Label : "Integration: off");
            if (broker.Online) Console.WriteLine($"Port {broker.Port}; certificate {broker.Fingerprint?[..8]}; paired with: {(broker.PairedUsers.Count == 0 ? "nobody" : string.Join(", ", broker.PairedUsers))}");
            Console.WriteLine($"Clipboard: {(c.ClipboardMode == "off" ? "not shared" : c.ClipboardFiles ? "text and files" : "text")}");
            if (broker.Online && broker.Note is { Length: > 0 } note) Console.WriteLine(note);
            Console.WriteLine($"Upload limit: {(c.UploadLimitMiB == 0 ? "none" : c.UploadLimitMiB + " MiB/s")}");
            foreach (var share in c.Shares)
            {
                var served = broker.Shares.FirstOrDefault(s => s.Name == share.Name);
                Console.WriteLine($"Shared folder \"{share.Name}\" ({(share.ReadOnly ? "read-only" : "read-write")}): {share.Path} — {served?.State ?? "offline"}{(served?.Error is { } error ? ": " + error : "")}");
            }
            if (broker.Connected && !broker.HelperMounts && c.Shares.Count > 0) Console.WriteLine("The Guest Tools helper in macOS is from before shared folders. It updates itself from this version; otherwise install it again.");
        }
        else if (command is "tools-share" or "tools-unshare")
        {
            var shares = c.Shares.ToList();
            if (command == "tools-unshare")
            {
                if (shares.RemoveAll(s => s.Name.Equals(Required("--name"), StringComparison.OrdinalIgnoreCase)) == 0) throw new ArgumentException("No shared folder has that name.");
            }
            else
            {
                var folder = Path.GetFullPath(Required("--folder"));
                if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("The folder does not exist: " + folder);
                if (options.GetValueOrDefault("--access", "write") is not ("write" or "read")) throw new ArgumentException("--access is write or read.");
                var name = options.GetValueOrDefault("--name") ?? ShareConfig.SuggestName(folder, shares.Select(s => s.Name));
                shares.RemoveAll(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                shares.Add(new ShareConfig(name, folder, options.GetValueOrDefault("--access") == "read"));
            }
            await Integration.ApplyShares(c, shares, c.UploadLimitMiB, cancel.Token);
            Console.WriteLine((shares.Count == 0 ? "No folder is shared." : "Shared folders: " + string.Join(", ", shares.Select(s => $"{s.Name}{(s.ReadOnly ? " (read-only)" : "")}")) + ".") + (c.IntegrationEnabled ? "" : " Guest Tools integration is off for this VM: turn it on with tools-enable."));
        }
        else if (command == "tools-upload-limit")
        {
            if (!int.TryParse(Required("--mib"), out int mib)) throw new ArgumentException("--mib is a whole number of MiB per second; 0 for no limit.");
            await Integration.ApplyShares(c, c.Shares, mib, cancel.Token);
            Console.WriteLine(mib == 0 ? "Uploads from the guest are not limited." : $"Uploads from the guest are limited to {mib} MiB/s.");
        }
        else if (command == "tools-install")
        {
            await InstallMedia.Insert(c, cancel.Token);
            Console.WriteLine("The install disk \"Weims Guest Tools\" is now in the VM. In macOS, open it and double-click \"Install Weims Guest Tools\".");
            Console.WriteLine("Nothing has to be typed; the disk pairs this VM for the next 10 minutes. Waiting for macOS (Ctrl+C stops waiting, the disk stays in).");
            DateTime? paired = null;
            while (true)
            {
                await Task.Delay(1000, cancel.Token);
                var broker = BrokerState.Read(c);
                if (await InstallMedia.Collect(c, broker, cancel.Token)) { Console.WriteLine($"Installed and paired with: {string.Join(", ", broker.PairedUsers)}. The install disk was removed."); break; }
                if (!broker.Online) throw new IOException("The integration component stopped.");
                if (broker.InstallOpen || broker.InstallMediaEjected) continue;
                // The code is used up or has run out. If a helper is connected it was used: the helper ejects the disk
                // a moment later, and Manager, if it is open, may be the one that unplugs it.
                if (!broker.Connected) throw new IOException("The 10 minutes passed without the helper pairing. The disk is still in the VM; run tools-install again for a new one.");
                paired ??= DateTime.UtcNow;
                if (DateTime.UtcNow - paired < TimeSpan.FromSeconds(20)) continue;
                Console.WriteLine($"Installed and paired with: {string.Join(", ", broker.PairedUsers)}. If the install disk is still in the VM, it goes when Manager or the status command next looks, or when the VM shuts down.");
                break;
            }
        }
        else if (command == "tools-pair")
        {
            await Integration.Command(c, "pair-begin", cancel.Token);
            Console.WriteLine("Waiting for macOS. In the guest, choose Weims Guest Tools (menu bar) > Pair with Host. Ctrl+C cancels.");
            // Nothing is typed: both sides show a four-digit number and the answer is given here.
            while (true)
            {
                await Task.Delay(500, cancel.Token);
                var broker = BrokerState.Read(c);
                if (!broker.PairingOpen) throw new IOException("The pairing window closed before a helper asked to pair.");
                if (broker.PairingDigits is not { } digits) continue;
                Console.Write($"macOS user {broker.PairingUser} asks to pair and shows a number. Manager's number is {digits}. Same number in macOS? [y/N] ");
                bool same = Console.ReadLine()?.Trim().ToLowerInvariant() is "y" or "yes";
                await Integration.Command(c, new System.Text.Json.Nodes.JsonObject { ["command"] = same ? "pair-confirm" : "pair-decline", ["digits"] = digits }, cancel.Token);
                Console.WriteLine(same ? "Paired." : "Declined. Nothing was paired.");
                break;
            }
        }
        else if (command == "usb-list")
        {
            var sessions = UsbSessions.Active(c);
            foreach (var d in UsbHost.List()) Console.WriteLine(UsbLine(d, sessions.FirstOrDefault(s => s.Device.Equals(d.InstanceId, StringComparison.OrdinalIgnoreCase))));
            if (UsbSessions.RepairPending()) Console.WriteLine("A USB session did not end cleanly; run usb-repair.");
        }
        else if (command == "usb-attach")
        {
            if (!(await VmService.State(c)).Running) throw new InvalidOperationException("The VM is not running.");
            var device = UsbSessions.Find(UsbHost.List(), Required("--device"));
            string mode = UsbSessions.ParseMode(options.GetValueOrDefault("--as") ?? (c.IsArm64 ? "usb" : null), device, readOnly);
            int port = UsbSessions.Attach(c, device, mode, readOnly);
            Console.WriteLine($"Giving {device.Name} ({device.Ids}) to the VM {(mode == UsbSessionState.ModeDisk ? "as a disk" + (readOnly ? ", read-only," : "") : "as a USB device")} on its USB port {port}. Confirm Windows' administrator prompt. Ctrl+C stops waiting; the device stays with the VM until usb-detach.");
            string last = "";
            while (true)
            {
                await Task.Delay(500, cancel.Token);
                var s = UsbSessions.Last(c).FirstOrDefault(x => x.Port == port && x.Device.Equals(device.InstanceId, StringComparison.OrdinalIgnoreCase));
                if (s == null) continue;
                var text = UsbSessions.Describe(s);
                if (text != last) { Console.WriteLine(text); last = text; }
                if (s.State == UsbSessionState.Connected) break;
                if (s.State is UsbSessionState.Failed or UsbSessionState.Ended) return 1;
            }
        }
        else if (command == "usb-detach")
        {
            var device = UsbSessions.Find(UsbHost.List(), Required("--device"));
            var s = UsbSessions.Active(c).FirstOrDefault(x => x.Device.Equals(device.InstanceId, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException("The VM does not have this device.");
            UsbSessions.Detach(c, s.Port);
            for (int i = 0; i < 60 && UsbSessions.Active(c).Any(x => x.Port == s.Port); i++) await Task.Delay(500, cancel.Token);
            Console.WriteLine(UsbSessions.Active(c).Any(x => x.Port == s.Port) ? "Asked the VM to give the device back; it has not yet." : "The device is back with Windows.");
        }
        else if (command == "tools-reset-pairing") { await Integration.Command(c, "pair-reset", cancel.Token); Console.WriteLine("Pairing reset. Every guest helper has to pair again."); }
        else if (command == "stop") { await VmService.StopAfterShutdown(c); Console.WriteLine("Stopped."); }
        else if (command == "shutdown-now") { await VmService.ShutdownNow(c); Console.WriteLine("Asked macOS to shut down now: apps quit without asking about unsaved documents. QEMU exits when the guest has powered off. In the first start after a runtime update macOS does not act on it yet; use shutdown then."); }
        else { await VmService.Shutdown(c); Console.WriteLine("Asked macOS to shut down. It asks about unsaved documents first; QEMU exits when the guest has powered off."); }
    }
    return 0;
}
catch (OperationCanceledException) { Console.Error.WriteLine("Cancelled. Source files are unchanged; incomplete preparation files may remain."); return 2; }
catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }

static string UsbLine(HostUsbDevice d, UsbSessionState? session)
    => $"{UsbSessions.ShortId(d)}  {d.Ids}  {d.Kind,-24} {d.Name}"
        + (session != null ? "  — " + UsbSessions.Describe(session) : d.NotOffered is { } why ? "  — " + why : "  — " + (d.CanBeDisk && d.CanBeUsb ? "as a disk (default) or as a USB device" : d.CanBeDisk ? "as a disk" : "as a USB device"));

sealed class ConsoleProgress : IProgress<string> { public void Report(string message) => Console.WriteLine(message); }
