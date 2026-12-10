// SPDX-License-Identifier: GPL-2.0-or-later
// The NBD server against the runtime's own qemu-img over a Unix domain socket file: the client is QEMU's nbd block
// driver, the same code the VM's QEMU uses. No VM, no administrator.
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json.Nodes;
using Weims.Core;
using Weims.Usb.Disk;

static class NbdInterop
{
    /// <summary>A folder outside AppData (sockets there fail for processes run from a packaged app) for images and sockets.</summary>
    public static string WorkFolder()
    {
        string folder = Path.Combine(Path.GetDirectoryName(QmpEndpoint.Folder())!, "nbd-test");
        Directory.CreateDirectory(folder);
        return folder;
    }

    public static string Opts(string socket) => $"driver=nbd,server.type=unix,server.path={socket.Replace('\\', '/')},export={NbdServer.DefaultExport}";

    public static (int Code, string Output) Run(string exe, IEnumerable<string> arguments, int seconds = 300)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(seconds * 1000)) { p.Kill(); p.WaitForExit(); return (-1, "timed out"); }
        return (p.ExitCode, stdout.Result + stderr.Result);
    }

    static string Sha(string path) { using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); return Convert.ToHexString(SHA256.HashData(f)); }

    static void Fill(string path, long length, int seed, bool zeroHoles)
    {
        using var f = new FileStream(path, FileMode.Create, FileAccess.Write);
        var rng = new Random(seed);
        var block = new byte[1 << 20];
        for (long done = 0, i = 0; done < length; done += block.Length, i++)
        {
            if (zeroHoles && i % 4 == 1) Array.Clear(block); else rng.NextBytes(block);
            f.Write(block, 0, (int)Math.Min(block.Length, length - done));
        }
    }

    /// <summary>Serves the store on a fresh socket in the folder for one client, runs the tool against it, and returns both outcomes.</summary>
    static async Task<(int Code, string Output, NbdEnd End, List<string> Log)> Against(IBlockStore store, string folder, Func<string, (int, string)> tool)
    {
        string socket = QmpEndpoint.PathFor("weims-nbd-q-" + Guid.NewGuid().ToString("N"), folder);
        var log = new List<string>();
        using var listener = NbdServer.Listen(socket);
        using var stop = new CancellationTokenSource();
        var served = new NbdServer(store, m => { lock (log) log.Add(m); }).Serve(listener, stop.Token);
        var (code, output) = await Task.Run(() => tool(socket));
        NbdEnd end;
        try { end = await served.WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (TimeoutException) { stop.Cancel(); end = await served; }
        listener.Dispose();
        try { File.Delete(socket); } catch (UnauthorizedAccessException) { } // in a locked folder: removed with it
        return (code, output, end, log);
    }

    public static async Task Run(string runtime, Action<bool, string> Check)
    {
        string img = Path.Combine(runtime, "qemu-img.exe");
        if (!File.Exists(img)) { Console.WriteLine("SKIP Q: no qemu-img.exe in " + runtime); return; }
        string work = WorkFolder();
        foreach (int sector in new[] { 512, 4096 })
        {
            string q = sector == 512 ? "Q1/Q2" : "Q4";
            const long Size = 64L << 20;
            string backing = Path.Combine(work, $"backing-{sector}.img"), source = Path.Combine(work, $"source-{sector}.img"), copy = Path.Combine(work, $"copy-{sector}.img");
            Fill(backing, Size, 11, zeroHoles: false);
            Fill(source, Size, 12, zeroHoles: true);
            File.Delete(copy);

            using (var store = new FileBlockStore(backing, readOnly: true, sector))
            {
                var info = await Against(store, QmpEndpoint.Folder(), s => Run(img, ["info", "--output=json", "--image-opts", Opts(s)]));
                long size = info.Code == 0 ? JsonNode.Parse(info.Output[info.Output.IndexOf('{')..])?["virtual-size"]?.GetValue<long>() ?? -1 : -1;
                Check(info.Code == 0 && size == Size && info.End == NbdEnd.Disconnected, $"{q} qemu-img info over NBD, {sector}-byte sectors: size {size} (expected {Size}), ended {info.End}{(info.Code == 0 ? "" : ": " + info.Output.Trim())}");

                var read = await Against(store, QmpEndpoint.Folder(), s => Run(img, ["convert", "-O", "raw", "--image-opts", Opts(s), copy]));
                Check(read.Code == 0 && read.End == NbdEnd.Disconnected && Sha(copy) == Sha(backing), $"{q} qemu-img convert reads the whole disk over NBD, {sector}-byte sectors: SHA-256 equal to the backing file{(read.Code == 0 ? "" : ": " + read.Output.Trim())}");
                lock (read.Log) Check(read.Log.Any(l => l.Contains(" 0 errors")), $"{q} no request of qemu-img's read was refused ({read.Log.LastOrDefault()})");
            }
            using (var store = new FileBlockStore(backing, readOnly: false, sector))
            {
                var write = await Against(store, QmpEndpoint.Folder(), s => Run(img, ["convert", "-n", "-f", "raw", source, "--target-image-opts", Opts(s)]));
                Check(write.Code == 0 && write.End == NbdEnd.Disconnected, $"{q} qemu-img convert writes a whole disk over NBD, {sector}-byte sectors{(write.Code == 0 ? "" : ": " + write.Output.Trim())}");
                Check(Sha(backing) == Sha(source), $"{q} afterwards the backing file equals the source, zero ranges included");
                if (sector == 4096)
                {
                    // 512-byte writes: QEMU's block layer reads and writes whole 4096-byte sectors around them, since the server said so.
                    var small = await Against(store, QmpEndpoint.Folder(), s => Run(img, ["bench", "-w", "-c", "2000", "-d", "4", "-s", "512", "-S", "1536", "--image-opts", Opts(s)]));
                    lock (small.Log) Check(small.Code == 0 && small.Log.Any(l => l.Contains(" 0 errors")), $"Q4 512-byte writes to a 4096-byte-sector disk are widened by QEMU, none refused ({small.Log.LastOrDefault()}){(small.Code == 0 ? "" : ": " + small.Output.Trim())}");
                }
            }
            foreach (var f in new[] { backing, source, copy }) File.Delete(f);
        }
        await SocketPlacement(img, Check);
    }

    /// <summary>
    /// Q5: whether a client without rights can reach a socket in a folder only administrators may write to. Without an
    /// administrator here, the folder is made this user's and then locked as the helper's folder is; the socket's
    /// own permissions are inherited from it. One folder lets this user read and write files in it, one read only.
    /// </summary>
    static async Task SocketPlacement(string img, Action<bool, string> Check)
    {
        var me = WindowsIdentity.GetCurrent().User!;
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "weims-nbd-q5-" + Guid.NewGuid().ToString("N")[..8]);
        string image = Path.Combine(WorkFolder(), "q5.img");
        Fill(image, 4 << 20, 13, false);
        try
        {
            foreach (bool write in new[] { true, false })
            {
                string folder = Path.Combine(root, write ? "rw" : "ro");
                Directory.CreateDirectory(folder);
                using var store = new FileBlockStore(image, readOnly: true);
                string? socket = null;
                var result = await Against(store, folder, s => { socket = s; Lock(folder, write); return Run(img, ["info", "--output=json", "--image-opts", Opts(s)], 30); });
                var fileRules = string.Join("; ", new FileInfo(socket!).Directory!.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                    .Select(r => $"{(r.IdentityReference.Equals(me) ? "this user" : r.IdentityReference.Equals(admins) ? "Administrators" : r.IdentityReference.Equals(system) ? "SYSTEM" : r.IdentityReference.Equals(users) ? "Users" : r.IdentityReference.Value)}:{r.FileSystemRights}"));
                if (write) Check(result.Code == 0 && result.End == NbdEnd.Disconnected, $"Q5 a socket in a folder this user cannot write to, with read and write on the socket file: qemu-img connects (folder: {fileRules}){(result.Code == 0 ? "" : ": " + result.Output.Trim())}");
                else Check(result.Code != 0 && result.End != NbdEnd.Disconnected, $"Q5 the same with read only on the socket file: qemu-img cannot connect ({result.Output.Trim().Split('\n').FirstOrDefault()})");
            }
        }
        finally
        {
            foreach (var folder in Directory.Exists(root) ? Directory.GetDirectories(root) : []) Unlock(folder);
            try { Directory.Delete(root, true); } catch (Exception e) { Console.WriteLine($"  Q5: {root} not removed: {e.Message}"); }
            File.Delete(image);
        }

        void Lock(string folder, bool write)
        {
            var s = new DirectorySecurity();
            s.SetAccessRuleProtection(true, false);
            var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            s.AddAccessRule(new(system, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            s.AddAccessRule(new(admins, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            s.AddAccessRule(new(users, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
            // On files only (the socket), not on the folder itself: this user cannot add, delete or rename anything there.
            s.AddAccessRule(new(me, write ? FileSystemRights.Read | FileSystemRights.Write : FileSystemRights.Read, InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly, AccessControlType.Allow));
            new DirectoryInfo(folder).SetAccessControl(s);
            // The socket file was made before the folder was locked: it takes the folder's inheritable rules now.
            foreach (var f in Directory.GetFiles(folder)) ResetFile(f);
        }

        void Unlock(string folder)
        {
            var s = new DirectorySecurity();
            s.SetAccessRuleProtection(false, false);
            s.AddAccessRule(new(me, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            try { new DirectoryInfo(folder).SetAccessControl(s); } catch (Exception e) { Console.WriteLine($"  Q5: {folder} not unlocked: {e.Message}"); }
        }

        static void ResetFile(string path)
        {
            // A socket file's own permissions are set by name, without opening it.
            var s = new FileSecurity();
            s.SetAccessRuleProtection(false, false);
            try { new FileInfo(path).SetAccessControl(s); } catch (Exception e) { Console.WriteLine($"  Q5: the socket file's permissions were not reset: {e.Message}"); }
        }
    }

    /// <summary>
    /// Q3: qemu-img bench, at queue depth 1 as the baseline was, against qemu-nbd (upstream's) and against this server,
    /// each serving the same file; prints the numbers. Not a check: it is measured and recorded.
    /// </summary>
    public static async Task Bench(string runtime, string qemuNbdFolder, string file)
    {
        string img = Path.Combine(runtime, "qemu-img.exe"), nbd = Path.Combine(qemuNbdFolder, "qemu-nbd.exe");
        long size = new FileInfo(file).Length;
        var runs = new (string Name, string[] Args)[]
        {
            ("1 MiB read", ["-c", (size >> 20).ToString(), "-d", "1", "-s", "1M"]),
            ("1 MiB write", ["-w", "-c", (size >> 20).ToString(), "-d", "1", "-s", "1M"]),
            ("128 KiB read", ["-c", (size >> 17).ToString(), "-d", "1", "-s", "128K"]),
            ("4 KiB read", ["-c", "100000", "-d", "1", "-s", "4K"]),
            ("4 KiB write", ["-w", "-c", "100000", "-d", "1", "-s", "4K"]),
            ("4 KiB read, depth 16", ["-c", "200000", "-d", "16", "-s", "4K"]),
        };
        static double Seconds(string output) => System.Text.RegularExpressions.Regex.Match(output, @"Run completed in ([0-9.]+) seconds") is { Success: true } m ? double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : double.NaN;
        static string Figure(string name, string[] args, double s)
        {
            long count = long.Parse(args[Array.IndexOf(args, "-c") + 1]);
            string unit = args[Array.IndexOf(args, "-s") + 1];
            long bytes = unit.EndsWith('M') ? long.Parse(unit[..^1]) << 20 : long.Parse(unit[..^1]) << 10;
            return $"{count * bytes / s / (1 << 20),8:F0} MiB/s {count / s,9:F0} requests/s";
        }
        foreach (var (name, args) in runs)
        {
            // upstream's qemu-nbd: the socket path must begin with '/', a path on the current drive.
            string drive = Path.GetPathRoot(Path.GetFullPath(file))!;
            string nbdSocketRelative = "/" + Path.GetRelativePath(drive, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, "qemu-nbd-bench.sock")).Replace('\\', '/');
            string nbdSocket = Path.Combine(drive, nbdSocketRelative.TrimStart('/'));
            File.Delete(nbdSocket);
            var info = new ProcessStartInfo(nbd) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = drive, RedirectStandardError = true };
            foreach (var a in new[] { "-k", nbdSocketRelative, "-f", "raw", "-x", NbdServer.DefaultExport, file }) info.ArgumentList.Add(a);
            using (var server = Process.Start(info)!)
            {
                for (int i = 0; i < 100 && !File.Exists(nbdSocket); i++) await Task.Delay(50);
                var (code, output) = Run(img, ["bench", .. args, "--image-opts", Opts(nbdSocket)]);
                Console.WriteLine($"Q3 qemu-nbd   {name,-22} {(code == 0 ? Figure(name, args, Seconds(output)) : "failed: " + output.Trim())}");
                if (!server.HasExited) { server.Kill(); server.WaitForExit(); }
            }
            File.Delete(nbdSocket);
            using var store = new FileBlockStore(file, readOnly: false);
            var ours = await Against(store, QmpEndpoint.Folder(), s => Run(img, ["bench", .. args, "--image-opts", Opts(s)]));
            Console.WriteLine($"Q3 Weims NBD  {name,-22} {(ours.Code == 0 ? Figure(name, args, Seconds(ours.Output)) : "failed: " + ours.Output.Trim())}");
        }
    }
}
