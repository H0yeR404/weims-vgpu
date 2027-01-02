// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;

namespace Weims.Core;

/// <summary>Recent Reims measurements, without paths, identifiers or free-form log messages.</summary>
public static class VmDiagnostics
{
    public static string LogPath(string directory, bool arm64) =>
        Path.Combine(directory, arm64 ? "qemu.log" : "stderr.log");

    public static string Recent(string directory, bool arm64)
    {
        var file = LogPath(directory, arm64);
        if (!File.Exists(file)) return "";
        try { return Read(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Text.Get("暂时无法读取运行日志", "Runtime log temporarily unavailable", "実行ログを一時的に取得できません");
        }
    }

    static string Read(string file)
    {
        // Bound both the seek and the read even while a busy QEMU is appending.
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var size = (int)Math.Min(stream.Length, 65536);
        stream.Seek(-size, SeekOrigin.End);
        var bytes = new byte[size];
        stream.ReadExactly(bytes);
        return Describe(System.Text.Encoding.UTF8.GetString(bytes));
    }

    // Read the last observation for each counter. Reims may print a running total
    // many times. Linux-only scheduler samples are absent on Windows, not zero.
    public static string Describe(string log)
    {
        var items = new List<string>();
        string Last(string pattern) => Regex.Match(log, pattern, RegexOptions.RightToLeft).Groups[1].Value;
        void Sample(string label, string pattern, string unit)
        {
            var value = Last(pattern);
            if (value.Length > 0) items.Add($"{label}  {value}{unit}");
        }

        Sample(Text.Get("虚拟显示器 0", "Guest display 0", "仮想画面 0"),
            @"\bdisplay 0 refreshes at ([0-9]{1,4}(?:\.[0-9]{1,3})?) Hz", " Hz");
        Sample(Text.Get("延迟帧 CPU 频率占峰值", "CPU clock at late frames vs peak", "フレーム遅延時の CPU 周波数の最大値比"),
            @"the host's CPUs under them at ([0-9]{1,3})% of their top clock at the guest's late", "%");
        Sample(Text.Get("vCPU 等待", "vCPU wait", "vCPU 待機"),
            @"the guest's CPUs waited ([0-9]{1,15}) ms in all for one of the host's", " ms");
        Sample(Text.Get("最近一次慢速 GPU 内存池分配", "Last slow GPU pool allocation", "直近の低速 GPU プール割り当て"),
            @"a make of rt's pool, number [0-9]+ of those of 20 ms or more: ([0-9]{1,12}(?:\.[0-9]{1,9})?) ms", " ms");
        Sample(Text.Get("最近一次长时间导入暂停", "Last long import pause", "直近の長い取り込み停止"),
            @"the guest stood still for ([0-9]{1,12}(?:\.[0-9]{1,9})?) ms, for an import of ", " ms");

        var counts = new Dictionary<string, ulong>();
        foreach (Match match in Regex.Matches(log,
            @"\b(rt-pipeline-cache-(?:part-read(?:-max)?-ns|hits|misses|bytes-most)|rt-imports|region-ahead-import-max-ns|guest-held-most-us|guest-holds-ran-out|guest-holds-refused|guest-not-held|rt-device-lost) ([0-9]{1,20})(?=,|\s|$)"))
            if (ulong.TryParse(match.Groups[2].Value, CultureInfo.InvariantCulture, out var value))
                counts[match.Groups[1].Value] = value;

        void Count(string key, string label, string unit = "")
        {
            if (counts.TryGetValue(key, out var value)) items.Add($"{label}  {value}{unit}");
        }
        Count("rt-imports", Text.Get("GPU 导入主机内存次数", "GPU imports of host memory", "GPU へのホストメモリ取り込み回数"));
        if (counts.TryGetValue("region-ahead-import-max-ns", out var importNs))
            items.Add(Text.Get("最长预导入耗时", "Longest advance import", "最長の事前取り込み時間")
                + FormattableString.Invariant($"  {importNs / 1_000_000.0:0.###} ms"));
        if (counts.TryGetValue("rt-pipeline-cache-bytes-most", out var peakBytes))
            items.Add(Text.Get("管线缓存峰值", "Peak pipeline cache size", "パイプラインキャッシュの最大サイズ")
                + FormattableString.Invariant($"  {peakBytes / 1048576.0:0.##} MiB"));
        Count("guest-held-most-us", Text.Get("最长同步暂停", "Longest synchronization pause", "最長の同期停止"), " µs");
        Count("guest-holds-ran-out", Text.Get("同步超时", "Pause timeouts", "同期タイムアウト"));
        Count("guest-holds-refused", Text.Get("暂停请求被拒绝", "Pause requests refused", "停止要求の拒否"));
        Count("guest-not-held", Text.Get("未暂停", "No pause", "停止なし"));
        Count("rt-pipeline-cache-part-read-ns", Text.Get("管线缓存分块读取总耗时", "Pipeline cache part reads, total", "パイプラインキャッシュ部分読み込み合計"), " ns");
        Count("rt-pipeline-cache-part-read-max-ns", Text.Get("最长分块读取", "Longest part read", "部分読み込みの最大値"), " ns");
        Count("rt-pipeline-cache-hits", Text.Get("管线缓存命中", "Pipeline cache hits", "パイプラインキャッシュヒット"));
        Count("rt-pipeline-cache-misses", Text.Get("管线缓存未命中", "Pipeline cache misses", "パイプラインキャッシュミス"));
        Count("rt-device-lost", Text.Get("GPU 设备丢失", "GPU device lost", "GPU デバイス喪失"));

        var gesture = Last(@"the touchpad: [^\r\n]{1,60} (goes to|is not on) the guest's trackpad");
        if (gesture != "")
            items.Add(gesture == "goes to"
                ? Text.Get("最近的手势记录已转交客机", "Last logged gesture forwarded", "直近のジェスチャー記録は転送済み")
                : Text.Get("最近的手势记录未转交客机", "Last logged gesture withheld", "直近のジェスチャー記録は未転送"));
        return items.Count == 0 ? "" : Text.Get("近期运行日志", "Recent runtime log", "最近の実行ログ") + "\n" + string.Join("\n", items);
    }
}
