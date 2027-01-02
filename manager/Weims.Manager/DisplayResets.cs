// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using Weims.Core;

namespace Weims.Manager;

// Only the explicit log action reads Windows events. Do not copy messages,
// crash dump paths or unrelated event data into a VM report.
internal static class DisplayResets
{
    public static string Recent(string logPath)
    {
        var file = new FileInfo(logPath);
        if (!file.Exists) return "";
        var first = file.CreationTimeUtc;
        var last = file.LastWriteTimeUtc.AddMinutes(2);
        if (first > last) return "";
        var window = $"TimeCreated[@SystemTime>='{Stamp(first)}' and @SystemTime<='{Stamp(last)}']";
        try
        {
            var resets = new List<string>();
            Check("System", $"*[System[Provider[@Name='Display'] and EventID=4101 and {window}]]", "Display 4101");
            Check("Application", $"*[System[Provider[@Name='Windows Error Reporting'] and EventID=1001 and {window}] and EventData[Data='LiveKernelEvent' and Data='141']]", "LiveKernelEvent 141");
            return resets.Count == 0 ? "" : Text.Get("同期主机 GPU 重置记录", "Host GPU reset events in this log window", "同じ期間のホスト GPU リセット") + "\n" + string.Join("\n", resets);

            void Check(string log, string filter, string name)
            {
                using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, filter) { ReverseDirection = true });
                using var latest = reader.ReadEvent();
                if (latest?.TimeCreated is DateTime when) resets.Add($"{name}  {Stamp(when.ToUniversalTime())}");
            }
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return Text.Get("无法读取主机 GPU 重置记录", "Host GPU reset history unavailable", "ホスト GPU リセット履歴を取得できません");
        }
    }

    static string Stamp(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
