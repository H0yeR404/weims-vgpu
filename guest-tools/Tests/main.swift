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

for (locale, date) in [("zh_CN", january), ("en_US", july), ("ja_JP", january)] {
    let choices = GuestTimeZone.rows(locale: Locale(identifier: locale), at: date)
    for (text, minutes) in [("UTC+1", 60), ("UTC-1", -60), ("UTC+0", 0), ("UTC+10", 600),
                            ("+05:45", 345), ("utc-09:30", -570), ("+08", 480), ("UTC+05:30", 330)] {
        let expected = choices.filter { TimeZone(identifier: $0.zone.id)!.secondsFromGMT(for: date) == minutes * 60 }
        let actual = choices.filter { $0.matches(text) }
        check(!expected.isEmpty && actual.map { $0.zone } == expected.map { $0.zone },
              "\(locale) \(text) selects only the exact offset on the preview date")
    }
    check(!choices.contains { $0.matches("UTC+1:60") || $0.matches("UTC-24:00") }, "invalid offsets never roll over")
}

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

// Simulate osascript locally. None of these processes requests authorization or sets a time zone.
func child(_ path: String, _ arguments: [String]) -> Process {
    let process = Process()
    process.executableURL = URL(fileURLWithPath: path)
    process.arguments = arguments
    return process
}
func until(_ done: () -> Bool) -> Bool {
    let limit = Date(timeIntervalSinceNow: 3)
    while !done() && limit.timeIntervalSinceNow > 0 {
        _ = RunLoop.current.run(mode: .default, before: Date(timeIntervalSinceNow: 0.01))
    }
    return done()
}
let change = TimeZoneChange()
var outcomes: [TimeZoneChange.Result] = []
func record(_ result: TimeZoneChange.Result) { outcomes.append(result) }
let abandoned = child("/bin/sleep", ["10"])
change.start(abandoned, completion: record)
check(change.isWaiting && abandoned.isRunning, "an unresponsive authorization leaves the caller free to close")
let duplicate = child("/bin/sleep", ["10"])
change.start(duplicate, completion: record)
check(!duplicate.isRunning, "a second click cannot start another authorization")
change.stopWaiting()
change.stopWaiting()
check(!change.isWaiting && outcomes.isEmpty, "closing stops the wait without claiming the change was cancelled")
let hung = child("/bin/sleep", ["10"])
change.start(hung, timeout: 0.2, completion: record)
check(until { !abandoned.isRunning && !hung.isRunning && !change.isWaiting } && outcomes == [.timedOut],
      "an old termination cannot complete a new wait and timeout releases the process")
for (token, expected) in [("done", TimeZoneChange.Result.completed), ("cancelled", .cancelled), ("unknown", .failed)] {
    outcomes = []
    change.start(child("/bin/echo", [token]), completion: record)
    check(until { !change.isWaiting } && outcomes == [expected], "authorization result \(token) is delivered once")
}
outcomes = []
// Keep an extra writer alive like a descendant of osascript, independently of
// the process exit notification. There is a result but no end of file.
final class OpenWriter: Process, @unchecked Sendable {
    var held: FileHandle?
    override func run() throws {
        let pipe = standardOutput as! Pipe
        let fd = dup(pipe.fileHandleForWriting.fileDescriptor)
        precondition(fd >= 0)
        held = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
        try super.run()
    }
}
let openWriter = OpenWriter()
openWriter.executableURL = URL(fileURLWithPath: "/bin/echo")
openWriter.arguments = ["cancelled"]
change.start(openWriter, timeout: 1, completion: record)
check(until { !change.isWaiting } && outcomes == [.cancelled], "a complete result does not require pipe EOF")
try openWriter.held?.close()
outcomes = []
change.start(child("/bin/sh", ["-c", "echo done; exit 1"]), completion: record)
check(until { !change.isWaiting } && outcomes == [.failed], "a failed process cannot report success")
outcomes = []
change.start(child("/no/such/weims-test-tool", []), completion: record)
check(!change.isWaiting && outcomes == [.failed], "launch failure leaves the panel usable")
check(TimeZone.autoupdatingCurrent.identifier == original, "previewing and receiving time zones never changes the system")
print("\(count) time zone checks passed.")
