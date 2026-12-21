// SPDX-License-Identifier: GPL-2.0-or-later
// Offscreen AppKit checks on macOS. Append to a temporary copy to exercise the private UI.
// out=$(mktemp -d)
// cat Sources/TimeZonePanel.swift Tests/panel.swift > "$out/main.swift"
// swiftc -swift-version 5 Sources/GuestTimeZone.swift "$out/main.swift" -o "$out/panel" && "$out/panel"
// Never activate the application, connect to a broker or run the authorization script.

var language = "en"
func L(_ english: String, _ chinese: String, _ japanese: String? = nil) -> String {
    language == "zh-CN" ? chinese : language == "ja" ? japanese ?? english : english
}

final class Client {
    var reply: GuestTimeZone?
    func requestWindowsTimeZone(_ callback: @escaping (GuestTimeZone?) -> Void) { callback(reply) }
    func cancelTimeZoneRequest() {}
}

extension TimeZonePanel {
    func checkPanel() {
        func check(_ ok: Bool, _ description: String) {
            if !ok { fatalError(description) }
            print("PASS \(language) \(description)")
        }
        let original = TimeZone.autoupdatingCurrent.identifier
        let zone = GuestTimeZone(original == "Asia/Tokyo" ? "Asia/Shanghai" : "Asia/Tokyo")!
        choose(keep)
        check(!apply.isEnabled && keep.state == .on, "keep is the default")
        choose(windows)
        check(!apply.isEnabled && !status.isHidden, "the broker is offline")
        client.reply = zone
        choose(windows)
        check(apply.isEnabled && target == zone, "Windows preview")
        choose(manual)
        search.stringValue = "UTC+1"
        filter()
        check(!filtered.isEmpty && filtered.allSatisfy { $0.offsetMinutes == 60 }, "exact UTC search")
        search.stringValue = zone.id
        filter()
        check(apply.isEnabled && target == zone, "manual preview")

        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/sleep")
        process.arguments = ["10"]
        waitForAuthorization(process, zone: zone)
        check(applying && !apply.isEnabled && !manual.isEnabled && !table.isEnabled, "no second change during authorization")
        check(close.isEnabled && window.standardWindowButton(.closeButton)?.isEnabled == true &&
              (window.delegate?.windowShouldClose?(window) ?? true), "the button and window both allow closing")
        windowWillClose(Notification(name: NSWindow.willCloseNotification, object: window))
        check(!applying && manual.isEnabled && table.isEnabled, "closing releases the controls")
        choose(windows)
        let limit = Date(timeIntervalSinceNow: 3)
        while process.isRunning && limit.timeIntervalSinceNow > 0 {
            RunLoop.current.run(until: Date(timeIntervalSinceNow: 0.01))
        }
        RunLoop.current.run(until: Date(timeIntervalSinceNow: 0.05))
        check(!process.isRunning && apply.isEnabled && target == zone, "a late result cannot replace the next preview")
        check(!window.isVisible && TimeZone.autoupdatingCurrent.identifier == original, "the panel stayed offscreen and changed no setting")
        var error: NSDictionary?
        check(NSAppleScript(source: GuestTimeZone.authorizationScript)?.compileAndReturnError(&error) == true,
              "the fixed authorization script compiles without executing")
    }
}

_ = NSApplication.shared.setActivationPolicy(.prohibited)
for locale in ["en", "zh-CN", "ja"] {
    language = locale
    let panel = TimeZonePanel(client: Client())
    panel.checkPanel()
}
