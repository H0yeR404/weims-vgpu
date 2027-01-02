// SPDX-License-Identifier: GPL-2.0-or-later
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Weims.Core;

int count = 0;
void Check(bool ok, string title) { if (!ok) throw new Exception(title); Console.WriteLine("PASS " + title); count++; }
async Task Reject(Func<Task> action, string title) { try { await action(); } catch { Check(true, title); return; } throw new Exception("Did not reject: " + title); }
var bytes = new byte[] { 1, 2, 3, 4 };
var digest = Convert.ToHexString(SHA256.HashData(bytes));
object Release(string tag, bool pre = false, bool draft = false, string? hash = null, string? url = null) => new {
 tag_name = tag, prerelease = pre, draft, body = "Notes", assets = new[] { new {
 name = $"Weims-Manager-{tag.TrimStart('v')}-Setup-x64.exe", size = bytes.Length, digest = "sha256:" + (hash ?? digest),
 browser_download_url = url ?? $"https://github.com/H0yeR404/weims-vgpu/releases/download/{tag}/Weims-Manager-{tag.TrimStart('v')}-Setup-x64.exe" } } };
string Json(params object[] values) => JsonSerializer.Serialize(values);
Check(ReleaseVersion.Parse("1.1.0-pre.10").CompareTo(ReleaseVersion.Parse("1.1.0-pre.2")) > 0, "numeric prerelease order");
Check(ReleaseVersion.Parse("1.1.0").CompareTo(ReleaseVersion.Parse("1.1.0-pre.99")) > 0, "stable follows preview");
Check(ReleaseVersion.Parse("v1.1.0+build").CompareTo(ReleaseVersion.Parse("1.1.0")) == 0, "build metadata ignored");
Check(ManagerUpdates.Select(Json(Release("v1.2.0-pre.1", true)), "1.1.0") == null, "stable ignores preview");
Check(ManagerUpdates.Select(Json(Release("v1.2.0", false, true)), "1.1.0") == null, "draft ignored");
Check(ManagerUpdates.Select(Json(Release("v1.3.0-pre.1", true), Release("v1.2.1")), "1.2.0", true)?.Tag == "v1.3.0-pre.1", "stable build on the preview channel is offered a preview");
Check(ManagerUpdates.Select(Json(Release("v1.2.1")), "1.2.0", true)?.Tag == "v1.2.1", "preview channel still offers stable releases");
Check(ManagerUpdates.Select(Json(Release("v1.2.0-pre.2", true), Release("v1.2.0")), "1.2.0-pre.1", false)?.Tag == "v1.2.0", "preview build on the stable channel is offered stable releases only");
Check(ManagerUpdates.Select(Json(Release("v1.3.0-pre.2", true), Release("v1.2.1")), "1.3.0-pre.1", false) == null, "leaving the preview channel never offers an older stable release");
Check(ManagerUpdates.Select(Json(Release("v1.3.0", true)), "1.2.0", false) == null, "a release GitHub marks as prerelease stays off the stable channel");
{
 // A local candidate is invisible until its GitHub release is public and stable.
 var candidate = Json(Release("v2.0.0", draft: true), Release("v2.0.0-preview.1", pre: true), Release("v1.5.0"));
 Check(ManagerUpdates.Select(candidate, "1.5.0") == null, "draft 2.0.0 and Preview 1 stay off stable 1.5.0");
 var promoted = Json(Release("v2.0.0"), Release("v2.0.0-preview.1", pre: true), Release("v1.5.0"));
 foreach (var from in new[] { "1.5.0", "2.0.0-preview.1", "2.0.0-preview.2" })
  Check(ManagerUpdates.Select(promoted, from)?.Tag == "v2.0.0", $"stable 2.0.0 upgrades {from}");
 Check(ManagerUpdates.Select(promoted, "2.0.0", true) == null, "no downgrade or reinstall after 2.0.0");
 Check(ManagerUpdates.AppId(ReleaseVersion.Parse("2.0.0")) == ManagerUpdates.AppId(ReleaseVersion.Parse("1.5.0")) &&
       ManagerUpdates.AppId(ReleaseVersion.Parse("2.0.0")) != ManagerUpdates.AppId(ReleaseVersion.Parse("2.0.0-preview.1")),
       "2.0.0 retains the stable installer identity and stays separate from Preview");
}
{
 // Installing an earlier version: the older releases, newest first, by channel.
 var listing = Json(Release("v1.3.1"), Release("v1.2.3-pre.1", true), Release("v1.4.0-pre.1", true), Release("v1.3.0"), Release("v1.2.0", false, true), Release("v1.4.0-pre.2", true), Release("v1.1.0"));
 var stableOnly = ManagerUpdates.SelectOlder(listing, "1.4.0-pre.1", false).Select(r => r.Tag).ToArray();
 Check(stableOnly.SequenceEqual(["v1.3.1", "v1.3.0", "v1.1.0"]), "earlier versions on the stable channel: stable releases older than this, newest first, drafts left out");
 var withPreviews = ManagerUpdates.SelectOlder(listing, "1.4.0-pre.1", true).Select(r => r.Tag).ToArray();
 Check(withPreviews.SequenceEqual(["v1.3.1", "v1.3.0", "v1.2.3-pre.1", "v1.1.0"]), "earlier versions on the preview channel include older previews, never this one or newer");
 var broken = Json(Release("v1.3.0", hash: "not-a-digest"), Release("v1.2.0", url: "https://example.com/Weims-Manager-1.2.0-Setup-x64.exe"), Release("v1.1.0"));
 Check(ManagerUpdates.SelectOlder(broken, "1.3.1", false).Select(r => r.Tag).SequenceEqual(["v1.1.0"]), "an earlier release without its digest or from another place is left out, not reported");
 Check(ManagerUpdates.AppId(ReleaseVersion.Parse("1.3.1")) != ManagerUpdates.AppId(ReleaseVersion.Parse("1.4.0-pre.1")), "a preview and a stable release install as two apps");
}
{
 string channelFolder = Path.Combine(Path.GetTempPath(), "weims-channel-" + Guid.NewGuid().ToString("N"));
 try
 {
  Check(ReleaseChannel.Read(channelFolder, "1.2.0") == "stable" && ReleaseChannel.Read(channelFolder, "1.2.0-pre.1") == "preview", "without a choice the channel follows the installed build");
  ReleaseChannel.Write(channelFolder, "preview"); Check(ReleaseChannel.Read(channelFolder, "1.2.0") == "preview", "chosen channel is kept");
  File.WriteAllText(Path.Combine(channelFolder, "update-channel.txt"), "nightly"); Check(ReleaseChannel.Read(channelFolder, "1.2.0") == "stable", "unknown saved channel falls back to the build's own");
  await Reject(() => { ReleaseChannel.Write(channelFolder, "nightly"); return Task.CompletedTask; }, "unknown channel is not saved");
  string fresh = Path.Combine(channelFolder, "never-chosen");
  Check(AutomaticUpdateCheck.Enabled(fresh), "automatic update checks are on where nothing was chosen");
  AutomaticUpdateCheck.SetEnabled(fresh, false); Check(!AutomaticUpdateCheck.Enabled(fresh) && File.ReadAllText(Path.Combine(fresh, "update-check.txt")) == "off", "turning automatic update checks off is kept");
  AutomaticUpdateCheck.SetEnabled(fresh, true); Check(AutomaticUpdateCheck.Enabled(fresh), "automatic update checks can be turned on again");
  File.WriteAllText(Path.Combine(fresh, "update-check.txt"), "maybe"); Check(AutomaticUpdateCheck.Enabled(fresh), "an unreadable choice leaves automatic update checks on");
  var newer = ManagerUpdates.Select(Json(Release("v1.3.0")), "1.2.3")!; var newest = ManagerUpdates.Select(Json(Release("v1.3.1")), "1.2.3")!;
  Check(AutomaticUpdateCheck.NoticeDue(fresh, newer), "a version found for the first time gets a notice");
  AutomaticUpdateCheck.NoticeShown(fresh, newer);
  Check(!AutomaticUpdateCheck.NoticeDue(fresh, newer), "a version gets its notice once");
  Check(AutomaticUpdateCheck.NoticeDue(fresh, newest), "a later version gets a notice of its own");
  Check(AutomaticUpdateCheck.Interval == TimeSpan.FromDays(1), "an open Manager checks once a day");
 }
 finally { if (Directory.Exists(channelFolder)) Directory.Delete(channelFolder, true); }
}
Check(ManagerUpdates.Select(Json(Release("v1.0.1")), "1.1.0-pre.1") == null, "preview never downgrades to older stable");
Check(ManagerUpdates.Select(Json(Release("v1.1.0-pre.1", true)), "1.1.0-pre.1") == null, "same version not offered");
Check(ManagerUpdates.Select(Json(Release("v1.1.0")), "1.1.0-pre.1")?.Tag == "v1.1.0", "preview may advance to stable");
Check(ManagerUpdates.Select(Json(Release("v1.1.0")), "1.1.0-pre.2")?.Tag == "v1.1.0", "pre.2 discovers promoted stable version");
Check(ManagerUpdates.Select(Json(Release("v1.1.1")), "1.1.0")?.Tag == "v1.1.1", "1.1.0 discovers the 1.1.1 maintenance release");
Check(ManagerUpdates.Select(Json(Release("v1.1.0-pre.2", true), Release("v1.1.0-pre.10", true)), "1.1.0-pre.1")?.Tag == "v1.1.0-pre.10", "highest compatible release selected");
await Reject(() => Task.FromResult(ManagerUpdates.Select(Json(Release("v1.2.0", hash:"bad")), "1.1.0")), "missing digest fails closed");
await Reject(() => Task.FromResult(ManagerUpdates.Select(Json(Release("v1.2.0", url:"https://evil.example/install.exe")), "1.1.0")), "foreign executable URL rejected");
await Reject(() => Task.FromResult(ReleaseVersion.Parse("1.1.0-pre.01")), "invalid leading zero rejected");
var folder = Path.Combine(Path.GetTempPath(), "weims-update-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(folder);
try {
 var release = ManagerUpdates.Select(Json(Release("v1.2.0")), "1.1.0")!;
 using var service = new ManagerUpdates(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }));
 var path = await service.Download(release, folder, null, CancellationToken.None);
 Check(File.ReadAllBytes(path).SequenceEqual(bytes), "download verified before publishing installer path");
 await Reject(() => service.Download(release with { Sha256 = new string('0',64) }, folder, null, CancellationToken.None), "checksum mismatch rejected");
 await Reject(() => service.Download(release with { Size = 3 }, folder, null, CancellationToken.None), "oversized download rejected");
 await Reject(() => service.Download(release with { Size = 5 }, folder, null, CancellationToken.None), "truncated download rejected");
 await Reject(() => service.Download(release, folder, null, new CancellationToken(true)), "cancelled download rejected");
 Check(Directory.GetFiles(folder, "*.partial").Length == 0, "failed and cancelled partials cleaned up");
 File.WriteAllText(path, "tampered");
 await Reject(() => ManagerUpdates.Verify(path, digest, CancellationToken.None), "cached executable reverified before install");
 using var unavailable = new ManagerUpdates(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
 await Reject(() => unavailable.Check("1.1.0", CancellationToken.None), "GitHub failure is not reported as up-to-date");
 if (args.Contains("--live")) {
  using var live = new ManagerUpdates();
  var found = await live.Check("1.0.0", CancellationToken.None);
  Check(found != null && found.Version.Preview == null, "real GitHub API stable release discovery");
  Console.WriteLine("Live release: " + found!.Tag);
  if (args.Contains("--published-stable")) {
   var promotion = await live.Check("1.1.0-pre.2", CancellationToken.None);
   Check(promotion?.Tag == "v1.1.0" && promotion.Version.Preview == null, "published 1.1.0 installer offered to pre.2");
  }
 }
 Console.WriteLine($"{count} update checks passed.");
} finally { Directory.Delete(folder, true); }
sealed class FakeHandler(Func<HttpRequestMessage,HttpResponseMessage> respond) : HttpMessageHandler {
 protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(respond(request)); }
}
