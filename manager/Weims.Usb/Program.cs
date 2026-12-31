// SPDX-License-Identifier: GPL-2.0-or-later
using Weims.Usb.Driver;

namespace Weims.Usb;

/// <summary>
/// The USB passthrough component of Weims Manager, started by Manager and the CLI (UsbSessions), never by hand:
///   forward --config PATH --device INSTANCE-ID --port N    gives the device to the running VM (no rights needed);
///   driver --device INSTANCE-ID --parent PID               the elevated helper the forwarder starts through UAC;
///   disk --config PATH --device INSTANCE-ID --port N [--read-only]   gives the device's disk to the running VM (no rights needed);
///   disk-serve --device INSTANCE-ID --parent PID [--read-only]      the elevated helper the disk session starts through UAC;
///   recover                                                elevated: puts back what sessions that did not end left.
/// </summary>
static class Program
{
    static async Task<int> Main(string[] args)
    {
        string? Option(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        try
        {
            switch (args.FirstOrDefault())
            {
                case "forward" when Option("--config") is { } config && Option("--device") is { } device && int.TryParse(Option("--port"), out int port) && port >= 0 && port < Weims.Core.UsbPorts.Count:
                    return await new Forwarder(Weims.Core.VmConfig.Load(config), device, port).Run();
                case "disk" when Option("--config") is { } config && Option("--device") is { } device && int.TryParse(Option("--port"), out int port) && port >= 0 && port < Weims.Core.UsbPorts.Count:
                    var vm = Weims.Core.VmConfig.Load(config);
                    if (vm.IsArm64) throw new InvalidOperationException("Physical disk attachment is Intel-only.");
                    return await new DiskAttach(vm, device, port, args.Contains("--read-only")).Run();
                case "disk-serve" when Option("--device") is { } device && int.TryParse(Option("--parent"), out int parent):
                    if (!DriverSession.Elevated()) return DriverSession.NotAdministrator;
                    HelperStore.Ensure();
                    using (var log = new StreamWriter(HelperStore.LogPath(device), append: true) { AutoFlush = true })
                        return new Disk.DiskServeSession(device, parent, args.Contains("--read-only"), m => { lock (log) log.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {DriverSession.Mask(m)}"); }).Run();
                case "driver" when Option("--device") is { } device && int.TryParse(Option("--parent"), out int parent):
                    if (!DriverSession.Elevated()) return DriverSession.NotAdministrator;
                    HelperStore.Ensure();
                    using (var log = new StreamWriter(HelperStore.LogPath(device), append: true) { AutoFlush = true })
                        return new DriverSession(device, parent, m => log.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {DriverSession.Mask(m)}")).Run();
                case "recover":
                    if (!DriverSession.Elevated()) return DriverSession.NotAdministrator;
                    HelperStore.Ensure();
                    using (var log = new StreamWriter(Path.Combine(HelperStore.Folder, "recover.log"), append: true) { AutoFlush = true })
                        return DriverSession.RecoverAll(m => log.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {DriverSession.Mask(m)}"));
                default:
                    return DriverSession.Usage;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "weims-usb-error.log"), $"{DateTime.Now:o} {args.FirstOrDefault()}: {DriverSession.Mask(e.ToString())}{Environment.NewLine}"); } catch (IOException) { }
            return 1;
        }
    }
}
