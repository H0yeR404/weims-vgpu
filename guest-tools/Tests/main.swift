// SPDX-License-Identifier: GPL-2.0-or-later
// Run without AppKit, a broker or administrator access:
// swiftc -swift-version 5 Sources/GuestTimeZone.swift Tests/main.swift -o /tmp/weims-zone-tests && /tmp/weims-zone-tests
import Foundation

var count = 0
func check(_ condition: Bool, _ message: String) {
    if !condition { fatalError(message) }
    count += 1
    print("PASS \(message)")
}

let original = TimeZone.autoupdatingCurrent.identifier
let shanghai = GuestTimeZone("Asia/Shanghai")!
check(shanghai.matchesCurrent("Asia/Shanghai"), "reapplying the current time zone is unnecessary")
check(!shanghai.matchesCurrent("Asia/Singapore"), "same UTC offset does not mean the same zone")
check(GuestTimeZone("Etc/UTC")?.matchesCurrent("GMT") == true, "Windows UTC maps to macOS GMT")
for invalid in [nil, "", "unrecognized", "../etc/passwd", "Asia/Shanghai\n", "Asia/Shanghai' ; exit",
                "Asia/Shanghai\0", "China Standard Time", "UTC+08:00", String(repeating: "a", count: 129)] as [String?] {
    check(GuestTimeZone(invalid) == nil, "an unknown or malformed time zone is rejected")
}
let january = ISO8601DateFormatter().date(from: "2026-01-15T12:00:00Z")!
let july = ISO8601DateFormatter().date(from: "2026-07-15T12:00:00Z")!
check(GuestTimeZone.label("America/Los_Angeles", at: january).contains("UTC-08:00")
    && GuestTimeZone.label("America/Los_Angeles", at: july).contains("UTC-07:00"), "the preview follows daylight saving time")
check(GuestTimeZone.label("Asia/Kathmandu", at: january).contains("UTC+05:45"), "the preview includes fractional hours")
let rows = GuestTimeZone.rows(locale: Locale(identifier: "zh_CN"), at: january)
check(rows.count > 300 && Set(rows.map { $0.zone.id }).count == rows.count, "the picker lists distinct system zones")
check(rows.contains { $0.zone == shanghai && $0.matches("上海") && $0.matches("shangHAI") && $0.matches("+08:00") },
      "search finds a localized city, an IANA name and an offset")
check(rows.contains { $0.zone == shanghai && $0.matches("中国标准时间") && $0.matches("UTC+8") },
      "search also accepts a localized zone name and a short offset")
check(rows.contains { $0.zone.id == "America/Los_Angeles" && $0.matches("UTC-8") }, "short negative offsets work as well")
let japan = GuestTimeZone.rows(locale: Locale(identifier: "ja_JP"), at: january)
check(japan.contains { $0.zone.id == "Asia/Tokyo" && $0.matches("東京") }, "Japanese city names are searchable")
check(rows.contains { $0.zone.id == "America/New_York" && $0.matches("new york") }, "spaces match underscores")
for (legacy, current) in [("America/Indianapolis", "America/Indiana/Indianapolis"),
                          ("America/Buenos_Aires", "America/Argentina/Buenos_Aires"),
                          ("Asia/Katmandu", "Asia/Kathmandu")] {
    let zone = GuestTimeZone(legacy)
    check(zone?.matchesCurrent(current) == true && rows.filter { $0.zone == zone && $0.matches(legacy) && $0.matches(current) }.count == 1,
          "the Windows name \(legacy) and \(current) share one searchable, locally supported entry")
}
check(rows.allSatisfy { $0.matches("") && !$0.matches("no-such-zone") }, "empty search restores the list and unknown names select nothing")

let query = WindowsTimeZoneRequest()
var replies: [GuestTimeZone?] = []
func collect(_ zone: GuestTimeZone?) { replies.append(zone) }
query.receive(id: nil, name: "Asia/Shanghai")
check(replies.isEmpty, "the default state ignores unsolicited host messages")
let first = query.begin(collect)
let second = query.begin(collect)
query.receive(id: nil, name: "Asia/Shanghai")
query.receive(id: first, name: "Asia/Shanghai")
check(replies.isEmpty && UUID(uuidString: second) != nil, "a missing ID or an earlier reply cannot fill a newer request")
query.receive(id: second, name: "Asia/Shanghai")
query.receive(id: second, name: "Asia/Tokyo")
check(replies == [shanghai], "only the first matching answer reaches the panel")
let cancelled = query.begin(collect)
query.cancel()
query.receive(id: cancelled, name: "Asia/Shanghai")
check(replies.count == 1, "closing the panel or switching to manual drops a pending reply")
let interrupted = query.begin(collect)
query.disconnect()
query.receive(id: interrupted, name: "Asia/Shanghai")
check(replies.count == 2 && replies.last! == nil, "disconnect ends a request without choosing a zone")
let timeout = query.begin(collect)
query.receive(id: timeout, name: nil)
query.receive(id: timeout, name: "Asia/Shanghai")
check(replies.count == 3 && replies.last! == nil, "a timeout or missing host mapping leaves the guest unchanged")
let malformed = query.begin(collect)
query.receive(id: malformed, name: "unknown")
check(replies.count == 4 && replies.last! == nil, "an unsupported host zone leaves manual selection available")
check(TimeZone.autoupdatingCurrent.identifier == original, "previewing and receiving time zones never changes the system")
print("\(count) time zone checks passed.")
