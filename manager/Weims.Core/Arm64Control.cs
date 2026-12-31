// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Weims.Core;

/// <summary>
/// Arm64 VMs use the upstream controller's registry and boot flow. Keep its paths and
/// commands separate from the Intel library and from any standalone reims-ctl install.
/// Building a command starts no process and creates no files.
/// </summary>
public static class Arm64Control
{
    public const string ToolsArchive = "Weims-Guest-Tools-ARM64.zip";
    public static string ToolsPath(string applicationDirectory) => Path.Combine(applicationDirectory, "guest-tools", ToolsArchive);

    public const string Help = """
        Weims.Cli arm64 create --name NAME --destination PATH --ipsw latest|VERSION|FILE [--disk-gib N] [settings]
        Weims.Cli arm64 list
        Weims.Cli arm64 set --name NAME [settings]
        Weims.Cli arm64 start --name NAME
        Weims.Cli arm64 shutdown --name NAME
        Weims.Cli arm64 tools-install --name NAME
        After login on macOS 27, tools-install sends a read-only Files disc. Copy its ZIP
        to Downloads, extract it and open Install Weims Guest Tools. Eject Files when done.
        Settings: --cpus N, --memory-gib N, --network true|false, --ssh-port 0|PORT,
        --resolution WxH, --borderless true|false, --audio true|false. Set also takes --microphone true|false.
        With networking and integration on, tools-install inserts the ARM64 pairing disk instead.
        Use arm64 status --name NAME for the shared config path and live accelerator.
        Shared tools and USB commands accept --config PATH just like Intel guests.
        All ARM64 commands accept --runtime PATH and --data-dir PATH.
        Windows x64 uses Rootstock when compatible, otherwise TCG. Create restores a new disk without starting it. The first
        start automatically restarts the VM and may retry after early failures. Keep the
        command open until it finishes.
        """;

    // The arguments after "arm64". Never forward arbitrary flags or infer --start.
    public static ProcessStartInfo Plan(string[] args, string applicationDirectory)
    {
        if (args.Length == 0 || args[0] is not ("create" or "list" or "set" or "start" or "shutdown" or "tools-install"))
            throw new ArgumentException("Unknown ARM64 command. Use arm64 --help.");
        var action = args[0];
        var options = new Dictionary<string, string>();
        for (int i = 1; i < args.Length; i += 2)
        {
            bool valid = args[i] switch
            {
                "--runtime" or "--data-dir" => true,
                "--name" => action != "list",
                "--destination" or "--ipsw" or "--disk-gib" => action == "create",
                "--cpus" or "--memory-gib" or "--network" or "--ssh-port" or "--audio" or "--resolution"
                    or "--borderless" => action is "create" or "set",
                "--microphone" => action == "set",
                _ => false
            };
            if (!valid || i + 1 == args.Length || string.IsNullOrWhiteSpace(args[i + 1])
                || args[i + 1].StartsWith("--", StringComparison.Ordinal) || !options.TryAdd(args[i], args[i + 1]))
                throw new ArgumentException("Invalid or duplicate option. Use arm64 --help.");
        }
        string Required(string key) => options.GetValueOrDefault(key) ?? throw new ArgumentException("Required: " + key);
        var dir = ProfileDirectory.Resolve(options.GetValueOrDefault("--data-dir"), applicationDirectory);
        var runtime = options.GetValueOrDefault("--runtime");
        if (runtime == null && File.Exists(Path.Combine(dir, "engine.json")))
            runtime = JsonSerializer.Deserialize<EngineSettings>(File.ReadAllText(Path.Combine(dir, "engine.json")))?.RuntimeBin;
        if (string.IsNullOrWhiteSpace(runtime))
            throw new InvalidOperationException("Select a Weims runtime with ARM64 support using --runtime PATH.");
        runtime = Path.GetFullPath(runtime);
        string Component(string name)
        {
            var path = Path.Combine(runtime, name);
            return File.Exists(path) ? path : throw new FileNotFoundException("Missing ARM64 runtime component: " + path);
        }

        var plan = new ProcessStartInfo(Component("reims-ctl.exe")) { WorkingDirectory = runtime, UseShellExecute = false };
        var env = plan.Environment;
        foreach (string key in env.Keys.Where(k => k.StartsWith("REIMS_", StringComparison.OrdinalIgnoreCase)).ToArray())
            env.Remove(key);
        env.Remove("WEIMS_OSK");
        env.Remove("WEIMS_ROOTSTOCK_EXPERIMENT");
        env.Remove("WEIMS_FORCE_TCG");
        env.Remove("WEIMS_ARM64_USB");
        env.Remove("WEIMS_ARM64_TRACKPAD");
        env["PATH"] = runtime + Path.PathSeparator + env["PATH"];
        env["REIMS_CTL_QEMU"] = Component("qemu-system-aarch64.exe");
        Component("qemu-img.exe");
        Component("reims-vgpu-compile.exe");
        var state = Path.Combine(dir, "arm64");
        env["XDG_CONFIG_HOME"] = Path.Combine(state, "config");
        env["XDG_DATA_HOME"] = Path.Combine(state, "data");
        env["XDG_CACHE_HOME"] = Path.Combine(state, "cache");
        // reims-ctl uses a directory hash to keep each QMP socket distinct on Windows.
        // Preserve LOCALAPPDATA and TEMP so even a deep/multibyte profile path works.

        var cmd = plan.ArgumentList;
        cmd.Add(action switch { "shutdown" => "stop", "tools-install" => "send", _ => action });
        if (action == "list") cmd.Add("--json");
        else
        {
            var name = Required("--name");
            if (!Regex.IsMatch(name, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]{0,63}\z"))
                throw new ArgumentException("Invalid ARM64 VM name. Use 1-64 ASCII letters, digits, _, . or -, starting with a letter, digit or _.");
            cmd.Add(name);
        }
        void Option(string flag, string value) { cmd.Add(flag); cmd.Add(value); }
        int Number(string key)
        {
            if (!int.TryParse(Required(key), NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0)
                throw new ArgumentException("Expected a positive integer for " + key);
            return n;
        }
        if (action == "create")
        {
            var destination = Path.GetFullPath(Required("--destination"));
            var ipsw = Required("--ipsw");
            if (ipsw != "latest" && !Regex.IsMatch(ipsw, @"\A[0-9]+(\.[0-9]+){0,2}\z"))
            {
                ipsw = Path.GetFullPath(ipsw);
                if (!ipsw.EndsWith(".ipsw", StringComparison.OrdinalIgnoreCase) || !File.Exists(ipsw))
                    throw new ArgumentException("Use latest, a version number or an existing .ipsw file.");
            }
            // Upstream checks for a free directory and can finish an interrupted restore there.
            Option("--dir", destination);
            Option("--ipsw", ipsw);
            if (options.ContainsKey("--disk-gib"))
            {
                int disk = Number("--disk-gib");
                if (disk is < 32 or > 2840) throw new ArgumentException("An ARM64 disk must be 32 to 2840 GiB.");
                Option("--disk-size", disk + "G");
            }
        }
        if (action == "shutdown") Option("--timeout", "0"); // The upstream default can power off a slow guest.
        if (action == "tools-install") cmd.Add(ToolsPath(applicationDirectory));
        int before = cmd.Count;
        if (options.ContainsKey("--cpus")) Option("--cpus", Number("--cpus").ToString(CultureInfo.InvariantCulture));
        if (options.ContainsKey("--memory-gib")) Option("--memory", Number("--memory-gib") + "G");
        foreach (var key in new[] { "--network", "--audio", "--borderless", "--microphone" })
        {
            if (!options.TryGetValue(key, out var value)) continue;
            if (value is not ("true" or "false")) throw new ArgumentException($"Use {key} true or false.");
            if (key == "--microphone") Option("--audio-input", value == "true" ? "default" : "off");
            else Option(key, value);
        }
        if (options.TryGetValue("--ssh-port", out var ssh))
        {
            if (ssh != "0" && Number("--ssh-port") is < 1024 or > 65535)
                throw new ArgumentException("Use --ssh-port 0 or a port in 1024–65535.");
            Option("--ssh-port", ssh);
        }
        if (options.TryGetValue("--resolution", out var size))
        {
            if (!Regex.IsMatch(size, @"\A[0-9]{3,4}x[0-9]{3,4}\z")) throw new ArgumentException("Use --resolution WxH.");
            Option("--resolution", size);
        }
        if (action == "set" && cmd.Count == before) throw new ArgumentException("Choose at least one ARM64 setting.");
        return plan;
    }

    public sealed record Guest(string Name, string Dir, string State)
    {
        public string? Accelerator { get; init; }
        public int? Pid { get; init; }
        public Settings? Arm64 { get; init; }
    }

    public sealed record Settings(int Cpus, int MemoryMiB, string Disk, string Socket, bool Network,
        bool Bridged, int? SshPort, bool Audio, bool Microphone, string Resolution, bool Borderless);

    // The package binds the controller and ARM64 QEMU. A bad or missing monitor still
    // permits the matching USB/input devices on the slower emulation path.
    sealed record RuntimeManifest(int Format, ArmBuild? Arm64);
    sealed record ArmBuild(string Accelerator, bool RootstockCompiled, bool RootstockAvailable, string CtlSha256,
        string QemuSha256, string MonitorVersion, int? MonitorAbi, string MonitorSha256, string UsbBus);
    static readonly JsonSerializerOptions ManifestOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    public const string MonitorHash = "4d8eba897058c2549848413f458d883dfd409c4036273438acdd49e8cdb23598";

    public static async Task<(bool Devices, bool Rootstock)> RuntimeSupport(ProcessStartInfo command)
    {
        var path = Path.Combine(command.WorkingDirectory, "weims-runtime.json");
        if (!File.Exists(path)) return default;
        static async Task<bool> Matches(string path, string digest)
        {
            if (!File.Exists(path)) return false;
            await using var file = File.OpenRead(path);
            return Convert.ToHexStringLower(await SHA256.HashDataAsync(file)) == digest;
        }
        try
        {
            var manifest = JsonSerializer.Deserialize<RuntimeManifest>(await File.ReadAllTextAsync(path), ManifestOptions);
            if (manifest is not { Format: 1, Arm64: { } arm }
                || !await Matches(command.FileName, arm.CtlSha256)
                || !await Matches(command.Environment["REIMS_CTL_QEMU"]!, arm.QemuSha256)) return default;
            var devices = arm.UsbBus == "weims.0";
            if (arm is not { Accelerator: "auto", RootstockCompiled: true, RootstockAvailable: true,
                MonitorVersion: "0.1.0-beta.2", MonitorAbi: 8, MonitorSha256: MonitorHash }) return (devices, false);
            try { return (devices, await Matches(Path.Combine(command.WorkingDirectory, "rootstock.bin"), MonitorHash)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (devices, false); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return default; }
    }

    public static async Task<FileStream> VerifiedMedia(string media, string expectedName)
    {
        using var sums = new StreamReader(typeof(Arm64Control).Assembly.GetManifestResourceStream("Weims.GuestTools.SHA256SUMS")!);
        var file = File.OpenRead(media);
        try
        {
            var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(file));
            if (Path.GetFileName(media) != expectedName || !sums.ReadToEnd().Split('\n').Any(line => line.TrimEnd() == hash + "  " + expectedName))
                throw new InvalidDataException(Text.Get("ARM64 Guest Tools 校验失败。", "ARM64 Guest Tools checksum mismatch.", "ARM64 Guest Tools の検証に失敗しました。"));
            file.Position = 0;
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    public static Guest[] ParseGuests(string json)
    {
        var guests = JsonSerializer.Deserialize<Guest[]>(json, JsonSerializerOptions.Web);
        if (guests == null || guests.Any(g => g == null || string.IsNullOrWhiteSpace(g.Name) || !Path.IsPathFullyQualified(g.Dir))
            || guests.Select(g => g.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != guests.Length)
            throw new InvalidDataException("Ambiguous or invalid ARM64 registry.");
        return guests;
    }

    public static bool CanStart(Guest selected, Guest[] guests) =>
        guests.Contains(selected) && guests.All(g => g.State == "stopped");

    // Upstream restore.rs emits "name: step: N%". The percentage is per step.
    // Never forward raw progress lines, which can include host and guest information.
    public static int? RestorePercent(string line)
    {
        var match = Regex.Match(line, @": ([0-9]{1,3})%\z");
        return match.Success && int.TryParse(match.Groups[1].Value, out var n) && n <= 100 ? n : null;
    }

    // Keep controller logs out of the interface. Only list emits machine-readable output.
    public static async Task<string> RunHidden(ProcessStartInfo plan, IProgress<int>? progress = null)
    {
        plan.CreateNoWindow = true;
        plan.RedirectStandardOutput = plan.RedirectStandardError = true;
        plan.StandardOutputEncoding = Encoding.UTF8;
        using var child = Process.Start(plan) ?? throw new IOException("Cannot run reims-ctl.");
        var errors = child.StandardError.BaseStream.CopyToAsync(Stream.Null);
        var result = "";
        if (plan.ArgumentList[0] == "list") result = await child.StandardOutput.ReadToEndAsync();
        else if (progress != null)
        {
            while (await child.StandardOutput.ReadLineAsync() is { } line)
                if (RestorePercent(line) is { } percent) progress.Report(percent);
        }
        else await child.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        await Task.WhenAll(errors, child.WaitForExitAsync());
        if (child.ExitCode != 0) throw new IOException($"reims-ctl ({child.ExitCode})");
        return result;
    }

    // list --json loads vm.toml (broken or missing if it cannot be parsed) but
    // omits the profile. Check only the selected VM. The pinned controller writes
    // name and profile as the first two root fields (vm.rs, host.rs). Fail closed
    // on a different layout rather than matching a comment, table or multiline string.
    public static void VerifyTarget(ProcessStartInfo command, Guest[] guests, Guest? expected = null)
    {
        var selected = guests.SingleOrDefault(g => g.Name == command.ArgumentList[1]);
        if (selected == null || expected != null && selected != (expected with { Accelerator = selected.Accelerator }) || !(command.ArgumentList[0] switch
            {
                "start" => CanStart(selected, guests),
                "stop" or "send" => selected.State == "running",
                "set" => selected.State == "stopped",
                _ => false
            }))
            throw new InvalidOperationException("Check the ARM64 list. The selection changed or the VM state prevents this operation.");

        var header = File.ReadLines(Path.Combine(selected.Dir, "vm.toml"))
            .Select(line => line.Trim()).Where(line => line.Length > 0 && !line.StartsWith('#')).Take(2).ToArray();
        bool Field(string key, string value) => header.Any(line =>
            Regex.IsMatch(line, $"""^{key}\s*=\s*("{Regex.Escape(value)}"|'{Regex.Escape(value)}')\s*(#.*)?$"""));
        if (!Field("name", selected.Name) || !Field("profile", "vmapple-arm64"))
            throw new InvalidDataException("The selected vm.toml does not match this ARM64 VM.");
    }

    // Only starts need the exclusive profile lock. A shutdown must still be
    // possible while another controller is waiting for the first boot to finish.
    public static async Task<IDisposable?> GuardTarget(ProcessStartInfo command, Guest? expected = null)
    {
        if (command.ArgumentList is not ["start" or "set" or "stop", _, ..] and not ["send", _, _])
            throw new ArgumentException("Expected an ARM64 start, set, stop or Guest Tools transfer.");
        FileStream? gate = null;
        try
        {
            if (command.ArgumentList[0] == "start")
            {
                command.Environment.Remove("WEIMS_ROOTSTOCK_EXPERIMENT");
                var home = Directory.CreateDirectory(command.Environment["XDG_DATA_HOME"]!);
                gate = File.Open(Path.Combine(home.FullName, "start.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            if (command.ArgumentList is ["send", _, var media])
            {
                // Pin the package to this build. Hold it read-only until reims-ctl finishes copying it.
                gate = await VerifiedMedia(media, ToolsArchive);
            }
            var list = new ProcessStartInfo(command.FileName) { WorkingDirectory = command.WorkingDirectory, UseShellExecute = false };
            list.Environment.Clear();
            foreach (var pair in command.Environment) list.Environment.Add(pair);
            list.ArgumentList.Add("list");
            list.ArgumentList.Add("--json");
            var guests = ParseGuests(await RunHidden(list));
            VerifyTarget(command, guests, expected);
            if (command.ArgumentList[0] == "start")
            {
                var selected = guests.Single(g => g.Name == command.ArgumentList[1]);
                var features = await RuntimeSupport(command);
                if (!features.Rootstock) command.Environment["WEIMS_FORCE_TCG"] = "1";
                if (features.Devices && selected.Arm64 != null)
                    Arm64Machines.ConfigureInput(command, Arm64Machines.Project(selected));
            }
            return gate;
        }
        catch { gate?.Dispose(); throw; }
    }
}
