// SPDX-License-Identifier: GPL-2.0-or-later
// Isolated real runtime test. Never loads a VM configuration or starts a guest.
using System.Security.Cryptography;
using System.Text.Json;
using Weims.Core;

if (args.Length < 2) throw new ArgumentException("Arguments: runtime-zip isolated-test-directory [--download]");
string test = Path.GetFullPath(args[1]);
if (Directory.Exists(test)) throw new IOException("Use a new test directory.");
Directory.CreateDirectory(test);
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(20));
var catalog = EnvironmentSetup.Catalog();
string dir = Path.Combine(test, "runtime");
EnvironmentSetup.ExtractVerified(args[0], dir, catalog.Runtime.Sha256, timeout.Token);
var engine = new EngineSettings { Qemu = Path.Combine(dir,"qemu-system-x86_64.exe"), RuntimeBin = dir, Bios = Path.Combine(dir,"pc-bios") };
await EnvironmentSetup.ValidateRuntime(engine, timeout.Token);
Console.WriteLine("PASS verified packaged runtime and input extension");
if (File.Exists(Path.Combine(dir, "reims-ctl.exe")) || File.Exists(Path.Combine(dir, "qemu-system-aarch64.exe")))
{
    // Only help and an isolated, empty registry. Never supply a disk or a start command.
    var list = Arm64Control.Plan(["list", "--runtime", dir, "--data-dir", Path.Combine(test, "empty")], test);
    var guests = Arm64Control.ParseGuests(await Arm64Control.RunHidden(list).WaitAsync(timeout.Token));
    if (guests.Length != 0) throw new Exception("The test registry must be empty.");
    var qemu = Path.Combine(dir, "qemu-system-aarch64.exe");
    using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "weims-runtime.json")));
    var arm = record.RootElement.GetProperty("arm64");
    var lab = arm.TryGetProperty("rootstock_compiled", out var compiled) && compiled.GetBoolean();
    var env = new Dictionary<string, string> { ["PATH"] = dir + ";" + Environment.GetEnvironmentVariable("PATH") };
    foreach (var (option, expected) in new[] { ("-machine", "vmapple"), ("-device", "reims-graphics-pci"), ("-accel", "tcg") })
    {
        var output = await ProcessRunner.Run(qemu, [option, "help"], env, timeout.Token);
        if (!output.Contains(expected)) throw new Exception("Missing ARM64 component: " + expected);
        if (option == "-accel" && output.Split('\n').Any(line => line.Trim() == "rootstock") != lab)
            throw new Exception("Rootstock registration disagrees with the Windows ARM64 build profile.");
    }
    var support = await Arm64Control.RuntimeSupport(list);
    if (lab)
    {
        if (!support.Rootstock || !support.Devices) throw new Exception("The Windows runtime must ship a matched controller, monitor and QEMU.");
        var manifestPath = Path.Combine(dir, "weims-runtime.json");
        var originalManifest = File.ReadAllBytes(manifestPath);
        var older = System.Text.Json.Nodes.JsonNode.Parse(originalManifest)!;
        try
        {
            // The former monitor has the same numeric ABI and a different boot layout.
            older["arm64"]!["monitor_version"] = "0.1.0-beta.2";
            File.WriteAllText(manifestPath, older.ToJsonString());
            if (await Arm64Control.RuntimeSupport(list) != (true, false)) throw new Exception("Version mismatch did not select TCG.");
        }
        finally { File.WriteAllBytes(manifestPath, originalManifest); }
        var monitor = Path.Combine(dir, "rootstock.bin");
        var saved = File.ReadAllBytes(monitor);
        try
        {
            File.Delete(monitor);
            if (await Arm64Control.RuntimeSupport(list) != (true, false)) throw new Exception("Missing monitor did not select TCG.");
            File.WriteAllBytes(monitor, [..saved, 0]);
            if (await Arm64Control.RuntimeSupport(list) != (true, false)) throw new Exception("Damaged monitor did not select TCG.");
        }
        finally { File.WriteAllBytes(monitor, saved); }
        if (!((await Arm64Control.RuntimeSupport(list)).Rootstock)) throw new Exception("Restored monitor unavailable.");
        var devices = await ProcessRunner.Run(qemu, ["-device", "help"], env, timeout.Token);
        foreach (var expected in new[] { "qemu-xhci", "usb-redir", "usb-weims-trackpad", "virtio-sound-pci" })
            if (!devices.Contains(expected)) throw new Exception("Missing ARM64 device " + expected);
        Console.WriteLine($"PASS Rootstock {Arm64Control.MonitorVersion}, ARM64 devices and missing, damaged or mismatched monitor fallback");
    }
    else if (arm.GetProperty("accelerator").GetString() != "tcg" || support.Rootstock || File.Exists(Path.Combine(dir, "rootstock.bin")))
        throw new Exception("TCG-only build unexpectedly includes Rootstock.");
    Console.WriteLine("PASS ARM64 controller, isolated registry, machine, graphics and accelerator");
}
var report = await EnvironmentSetup.Detect(engine, timeout.Token); Console.WriteLine(report.Details);
if (!report.SupportedHost || !report.RuntimeReady || !report.PowerShellReady) throw new Exception("Host/runtime detection failed.");
Console.WriteLine("PASS real environment detection");
var ensureRoot = Path.Combine(test, "reuse-check");
var reused = await EnvironmentSetup.Ensure(engine, ensureRoot, new Progress<string>(Console.WriteLine), timeout.Token);
if (!ReferenceEquals(engine, reused) || Directory.Exists(ensureRoot)) throw new Exception("Valid runtime should be reused without downloading or changing paths.");
Console.WriteLine("PASS one-click setup reuses validated runtime without downloading");
bool cancelled = false;
try { await EnvironmentSetup.Ensure(new EngineSettings(), Path.Combine(test, "cancelled"), new Progress<string>(), new CancellationToken(true)); }
catch (OperationCanceledException) { cancelled = true; }
if (!cancelled || Directory.Exists(Path.Combine(test, "cancelled"))) throw new Exception("Cancelled setup must not create runtime files.");
Console.WriteLine("PASS cancelled automatic setup leaves paths untouched");
// A runtime that Manager installed is replaced once the catalog names another version; the tested runtime is moved, not copied.
string data = Path.Combine(test, "managed"), installId = Guid.NewGuid().ToString("N");
string current = Path.Combine(data, "runtimes", catalog.Runtime.Version + "-" + installId), old = Path.Combine(data, "runtimes", "weims-runtime-0.0.0-" + installId);
Directory.CreateDirectory(Path.GetDirectoryName(current)!);
for (int attempt = 0; ; attempt++) { try { Directory.Move(dir, current); break; } catch (IOException) when (attempt < 20) { await Task.Delay(500); } }
EngineSettings At(string folder) => new() { Qemu = Path.Combine(folder,"qemu-system-x86_64.exe"), RuntimeBin = folder, Bios = Path.Combine(folder,"pc-bios") };
var managed = At(current);
if (!ReferenceEquals(managed, await EnvironmentSetup.Ensure(managed, data, new Progress<string>(Console.WriteLine), timeout.Token)) || (await EnvironmentSetup.Detect(managed, timeout.Token, data)).RuntimeOutdated)
    throw new Exception("A managed runtime of the catalog's version should be kept.");
Console.WriteLine("PASS managed runtime of the catalog's version is kept");
// QEMU has just run from the folder; Windows can hold it for a moment after the process is gone.
for (int attempt = 0; ; attempt++) { try { Directory.Move(current, old); break; } catch (IOException) when (attempt < 20) { await Task.Delay(500); } }
var outdated = At(old);
var seen = await EnvironmentSetup.Detect(outdated, timeout.Token, data);
if (!seen.RuntimeOutdated) throw new Exception("A managed runtime of another version should be reported as outdated.");
if (seen.RuntimeUpdateRequired != catalog.Runtime.Required) throw new Exception("An outdated managed runtime must be replaced exactly when the catalog says so.");
if (!ReferenceEquals(outdated, await EnvironmentSetup.Ensure(outdated, data, new Progress<string>(), timeout.Token))) throw new Exception("Starting a VM should keep a working runtime, outdated or not.");
using var stop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
var steps = new StopAtPackage(stop, catalog.Runtime.Version); bool replaced = false;
try { await EnvironmentSetup.Ensure(outdated, data, steps, stop.Token, replaceOutdated: true); replaced = true; } catch (OperationCanceledException) { }
if (replaced || !steps.Reached || Directory.GetDirectories(Path.Combine(data, "runtimes")).Length != 1 || !File.Exists(outdated.Qemu))
    throw new Exception("An outdated managed runtime should be preserved when preparing its replacement is cancelled.");
Console.WriteLine("PASS the outdated runtime remains available when its replacement is cancelled");
if (catalog.Runtime.Url == "bundled:runtime")
{
    var updated = await EnvironmentSetup.Ensure(outdated, data, new Progress<string>(Console.WriteLine), timeout.Token, replaceOutdated: true);
    if (updated.Qemu == outdated.Qemu || !File.Exists(outdated.Qemu) || !updated.SupportsTrackpadGestures || EnvironmentSetup.RuntimeOutdated(updated, data))
        throw new Exception("The bundled runtime must provide gestures, become current and leave the former installation intact.");
    Console.WriteLine("PASS bundled runtime replaces an old managed runtime offline and enables gestures");
}
// --old-runtime FOLDER: a runtime of 1.2.0-pre.1 or earlier in a place of the user's own choosing must be reported as
// one that has to be replaced, although such a place is never called outdated.
int oldAt = Array.IndexOf(args, "--old-runtime");
if (oldAt >= 0)
{
    var chosen = At(Path.GetFullPath(args[oldAt + 1]));
    if (!await EnvironmentSetup.RuntimeIncompatible(chosen, timeout.Token)) throw new Exception("The old runtime should be recognised as incompatible.");
    var found = await EnvironmentSetup.Detect(chosen, timeout.Token, data);
    if (found.RuntimeReady || !found.RuntimeUpdateRequired || EnvironmentSetup.RuntimeOutdated(chosen, data)) throw new Exception("An incompatible runtime of the user's own must be reported as a required update.");
    if (await EnvironmentSetup.RuntimeIncompatible(outdated, timeout.Token)) throw new Exception("The current runtime must not be called incompatible.");
    Console.WriteLine("PASS a runtime of 1.2.0-pre.1 or earlier in a folder of the user's own is reported as a required update");
}
// Test the network error path with a mock, even for a build with a bundled runtime.
var remote = catalog.Runtime.Url == "bundled:runtime" ? catalog.Runtime with { Url = "https://github.com/test/runtime.zip" } : catalog.Runtime;
try
{
    using var missing = new HttpClient(new Answer(System.Net.HttpStatusCode.NotFound));
    await EnvironmentSetup.InstallPackage(remote, Path.Combine(test, "missing"), new Progress<string>(), timeout.Token, missing);
    throw new Exception("A missing package must not install.");
}
catch (IOException e) when (e.Message.Contains(remote.Version) && e.Message.Contains("404") && e.Message.Contains(remote.Url)) { Console.WriteLine("PASS a package missing from the release page is reported with its name and address"); }
if (Directory.Exists(Path.Combine(test, "missing")) && Directory.GetFileSystemEntries(Path.Combine(test, "missing")).Length != 0) throw new Exception("A failed download must leave nothing behind.");
if (args.Contains("--powershell"))
{
    string psDir = await EnvironmentSetup.InstallPackage(catalog.PowerShell, test, new Progress<string>(Console.WriteLine), timeout.Token);
    await EnvironmentSetup.CheckPowerShell(Path.Combine(psDir, "pwsh.exe"), timeout.Token);
    Console.WriteLine("PASS official PowerShell download, checksum and private execution");
}
if (args.Contains("--download"))
{
    // Remove development PowerShell and MSYS2 from PATH to exercise private PowerShell download.
    Environment.SetEnvironmentVariable("PATH", Environment.GetFolderPath(Environment.SpecialFolder.System));
    var installed = await EnvironmentSetup.Ensure(new EngineSettings(), Path.Combine(test,"download"), new Progress<string>(Console.WriteLine), timeout.Token);
    if (!Path.IsPathFullyQualified(installed.PowerShell) || !installed.SupportsFreePointer) throw new Exception("Private runtime was not prepared.");
    await EnvironmentSetup.CheckPowerShell(installed.PowerShell, timeout.Token);
    Console.WriteLine("PASS clean-PATH automatic runtime and PowerShell installation");
}

sealed class Answer(System.Net.HttpStatusCode status) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(new HttpResponseMessage(status));
}
// Cancel before the runtime is read from the installation folder or requested from GitHub.
sealed class StopAtPackage(CancellationTokenSource stop, string version) : IProgress<string>
{
    public bool Reached;
    public void Report(string value)
    {
        Console.WriteLine(value);
        if (value.EndsWith(version, StringComparison.Ordinal)) { Reached = true; stop.Cancel(); }
    }
}
