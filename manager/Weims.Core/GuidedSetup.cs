// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Weims.Core;

public static class GuidedSetup
{
    public static string Helper(EngineSettings engine) => Path.Combine(Path.GetDirectoryName(engine.Qemu) ?? "", "reims-util.exe");
    public static string BootFiles(EngineSettings engine) => Path.Combine(Path.GetDirectoryName(engine.Qemu) ?? "", "boot");
    public sealed record Release(string Slug, string Number, string Name)
    {
        public string Label => $"macOS {Number}  {Name}";
    }

    // Keep this subset in the order offered by reims-util online-installer.
    public static IReadOnlyList<Release> Releases { get; } = [
        new("tahoe", "26", "Tahoe"), new("sequoia", "15", "Sequoia"),
        new("sonoma", "14", "Sonoma"), new("ventura", "13", "Ventura"),
        new("monterey", "12", "Monterey"), new("big-sur", "11", "Big Sur")
    ];

    public static Release RecoveryVersion(string version) => Releases.FirstOrDefault(v =>
        v.Slug.Equals(version, StringComparison.OrdinalIgnoreCase) || v.Number == version
        || v.Name.Equals(version, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException(Text.Get("可选 Intel 恢复版本为 11、12、13、14、15 和 26。",
            "Choose Intel recovery 11, 12, 13, 14, 15 or 26.", "Intel の復元は 11、12、13、14、15、26 から選んでください。"));

    public static bool Available(EngineSettings engine) => File.Exists(Helper(engine)) && File.Exists(Path.Combine(BootFiles(engine), "ReimsGraphics.rom"));

    public static async Task EnsureRuntime(EngineSettings engine, string data, IProgress<string> progress, CancellationToken token)
    {
        if (Available(engine)) { await EnvironmentSetup.ValidateRuntime(engine, token); await EnvironmentSetup.CheckPowerShell(engine.PowerShell, token); return; }
        var prepared = await EnvironmentSetup.Prepare(data, progress, token);
        if (!Available(prepared)) throw new IOException(Text.Get("运行包不含自动安装组件，请更新预发布版。", "Runtime lacks guided setup. Update the prerelease.", "ランタイムにガイド付きセットアップが含まれていません。プレリリースをアップデートしてください。"));
        JsonFiles.Write(Path.Combine(data, "engine.json"), prepared);
        engine.Qemu = prepared.Qemu; engine.RuntimeBin = prepared.RuntimeBin; engine.Bios = prepared.Bios; engine.PowerShell = prepared.PowerShell;
    }

    public static (int Qmp, int Ssh) FreePorts()
    {
        var a = new TcpListener(IPAddress.Loopback, 0); var b = new TcpListener(IPAddress.Loopback, 0);
        try { a.Start(); b.Start(); return (((IPEndPoint)a.LocalEndpoint).Port, ((IPEndPoint)b.LocalEndpoint).Port); }
        finally { a.Stop(); b.Stop(); }
    }

    public static async Task<VmConfig> Create(string name, string destination, string? image, int diskGiB,
        EngineSettings engine, string data, IProgress<string> progress, CancellationToken token, string? model = null,
        string version = "tahoe", bool network = true)
    {
        var release = RecoveryVersion(version);
        // Validate user choices before any network or runtime installation. A model name that is no choice is
        // refused here; whether the runtime can make it is asked once the runtime is there.
        if (model != null && MacModel.Find(model) == null) MacModel.Require(engine, model);
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[a-zA-Z0-9][a-zA-Z0-9_-]{0,47}$") || diskGiB < 64 || diskGiB > 2048)
            throw new InvalidDataException(Text.Get("名称须为 1–48 个英文字母、数字、短横线或下划线；容量为 64–2048 GiB。", "Use a 1–48 character name (letters, digits, hyphen, underscore) and 64–2048 GiB capacity.", "名前は 1〜48 文字（英字、数字、ハイフン、アンダースコア）、容量は 64〜2048 GiB にしてください。"));
        if (!Path.IsPathFullyQualified(destination) || Directory.Exists(destination) || File.Exists(destination))
            throw new IOException(Text.Get("请选择尚不存在的完整目标路径。", "Choose a new absolute destination path.", "新しい保存先を絶対パスで選んでください。"));
        if (!string.IsNullOrWhiteSpace(image) && (!File.Exists(image) || !new[] { ".dmg", ".img" }.Contains(Path.GetExtension(image).ToLowerInvariant())))
            throw new InvalidDataException(Text.Get("请选择现有 BaseSystem.dmg / .img。", "Select an existing BaseSystem.dmg / .img.", "既存の BaseSystem.dmg / .img を選択してください。"));
        await EnsureRuntime(engine, data, progress, token);
        var work = Path.Combine(data, "preparation", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(work);
        // One helper uses the shared download cache at a time, including across CLI/GUI processes.
        using var preparationLock = new FileStream(Path.Combine(data, "preparation.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        string boot = BootFiles(engine);
        // Asked only now: the runtime that was just prepared is the one whose reims-util makes the image.
        var args = BootImage.HelperArguments(engine, Path.Combine(work, "OpenCore.img"), null, model == null ? null : MacModel.Require(engine, model).Id);
        progress.Report(Text.Get("生成独立 OpenCore 并准备固件…", "Generating independent OpenCore and preparing firmware…", "独立した OpenCore を生成し、ファームウェアを準備しています…"));
        await RunHelper(engine, args, data, progress, token);
        if (string.IsNullOrWhiteSpace(image))
        {
            progress.Report(Text.Get($"从 Apple 下载并校验 {release.Label} 恢复镜像…",
                $"Downloading and verifying {release.Label} recovery from Apple…",
                $"Apple から {release.Label} の復元イメージをダウンロードして検証しています…"));
            var recovery = Path.Combine(data, "recovery", release.Slug);
            Directory.CreateDirectory(recovery);
            var result = await RunHelper(engine, ["--json", "online-installer", release.Slug, "-o", recovery], data, progress, token);
            // The helper's verified output is authoritative, not an arbitrary cached DMG.
            image = result.GetProperty("result").GetProperty("image").GetString();
        }
        var ports = FreePorts();
        var request = new RecoveryRequest(name, destination, image!, diskGiB, Path.Combine(work, "OpenCore.img"),
            Path.Combine(work, "OVMF_CODE.fd"), Path.Combine(work, "OVMF_VARS.fd"), Path.Combine(boot, "ReimsGraphics.rom"), ports.Qmp, ports.Ssh);
        var config = await RecoveryService.Create(request, engine, progress, token);
        config.NetworkEnabled = network;
        config.FreePointer = engine.SupportsFreePointer; config.DisplayMode = "auto"; config.BootSet = BootImage.SetId(engine) ?? ""; config.Save();
        foreach (var license in Directory.EnumerateFiles(work, "*License*")) File.Copy(license, Path.Combine(config.DirectoryPath, "firmware", Path.GetFileName(license)));
        return config;
    }

    public static async Task<JsonElement> RunHelper(EngineSettings engine, IEnumerable<string> args, string data, IProgress<string> progress, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(TimeSpan.FromHours(1)); token = deadline.Token;
        var info = new ProcessStartInfo(Helper(engine)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        info.Environment["XDG_CACHE_HOME"] = Path.Combine(data, "cache");
        info.Environment["PATH"] = engine.RuntimeBin + ";" + Environment.GetEnvironmentVariable("PATH");
        using var process = Process.Start(info) ?? throw new IOException("Cannot start reims-util.");
        var error = process.StandardError.ReadToEndAsync(token); JsonElement done = default; string? helperError = null;
        try
        {
            while (await process.StandardOutput.ReadLineAsync(token) is string line)
            {
                using var doc = JsonDocument.Parse(line); var e = doc.RootElement;
                if (e.TryGetProperty("event", out var type) && type.GetString() == "done") done = e.Clone();
                else if (e.TryGetProperty("message", out var message))
                {
                    if (type.GetString() == "error") helperError = message.GetString();
                    progress.Report(message.GetString() ?? "");
                }
                else if (type.GetString() == "progress" && e.TryGetProperty("done", out var bytes))
                    progress.Report(Text.Get("下载 / 校验：", "Download / verification: ", "ダウンロード / 検証：") + bytes.GetInt64() / 1048576 + " MiB");
            }
            await process.WaitForExitAsync(token);
            if (process.ExitCode != 0) throw new IOException("reims-util: " + helperError + " " + await error);
            if (done.ValueKind == JsonValueKind.Undefined) throw new IOException("reims-util returned no completion record.");
            return done;
        }
        catch { if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(); } throw; }
    }
}
