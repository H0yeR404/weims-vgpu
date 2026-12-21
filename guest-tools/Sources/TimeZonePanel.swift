// SPDX-License-Identifier: GPL-2.0-or-later
import AppKit

/// A one-time change. Opening the panel never asks the host for a zone or changes a setting.
/// Keep the panel nonmodal so the main queue can continue to serve the broker and shared folders.
final class TimeZonePanel: NSObject, NSWindowDelegate, NSTableViewDataSource, NSTableViewDelegate, NSSearchFieldDelegate {
    private static let panelWidth: CGFloat = 470
    private let client: Client
    private let window = NSPanel(contentRect: NSRect(x: 0, y: 0, width: TimeZonePanel.panelWidth, height: 250), styleMask: [.titled, .closable], backing: .buffered, defer: false)
    private let current = NSTextField(wrappingLabelWithString: "")
    private let keep = NSButton(radioButtonWithTitle: L("Keep the current macOS time zone", "保持 macOS 当前时区", "macOS の現在の時間帯を保持"), target: nil, action: nil)
    private let windows = NSButton(radioButtonWithTitle: L("Use Windows time zone", "使用 Windows 时区", "Windows の時間帯を使う"), target: nil, action: nil)
    private let manual = NSButton(radioButtonWithTitle: L("Choose manually", "手动选择时区", "時間帯を手動で選択"), target: nil, action: nil)
    private let search = NSSearchField()
    private let table = NSTableView()
    private let picker = NSStackView()
    private let status = NSTextField(wrappingLabelWithString: "")
    private let hint = NSTextField(wrappingLabelWithString: L(
        "Apply changes the time zone once and requires macOS administrator approval. Automatic time zone settings in Date & Time may change it again.",
        "应用时需要 macOS 管理员授权。时区只更改一次。如果“日期与时间”中开启了自动设定时区，macOS 可能会再次更改它。",
        "変更は一度だけで、macOS 管理者の認証が必要です。「日付と時刻」で時間帯の自動設定がオンの場合、後で変更されることがあります。"))
    private let close = NSButton(title: L("Close", "关闭", "閉じる"), target: nil, action: nil)
    private let apply = NSButton(title: L("Apply", "应用", "適用"), target: nil, action: nil)
    private var rows: [GuestTimeZone.Row] = []
    private var filtered: [GuestTimeZone.Row] = []
    private var target: GuestTimeZone?
    private var applying = false

    init(client: Client) {
        self.client = client
        super.init()
        window.title = L("Time Zone", "时区", "時間帯")
        window.isReleasedWhenClosed = false
        window.hidesOnDeactivate = false
        window.delegate = self
        current.font = .boldSystemFont(ofSize: 14)
        for button in [keep, windows, manual] {
            button.target = self
            button.action = #selector(choose(_:))
        }
        search.placeholderString = L("City, time zone or UTC offset", "城市、时区或 UTC 偏移", "都市、時間帯、UTC オフセット")
        search.delegate = self
        search.setAccessibilityLabel(search.placeholderString)
        table.headerView = nil
        table.autoresizingMask = [.width]
        table.addTableColumn(NSTableColumn(identifier: NSUserInterfaceItemIdentifier("zone")))
        table.columnAutoresizingStyle = .lastColumnOnlyAutoresizingStyle
        table.delegate = self
        table.dataSource = self
        table.rowHeight = 23
        table.setAccessibilityLabel(manual.title)
        let scroll = NSScrollView()
        scroll.hasVerticalScroller = true
        scroll.borderType = .bezelBorder
        scroll.documentView = table
        scroll.heightAnchor.constraint(equalToConstant: 152).isActive = true
        picker.orientation = .vertical
        picker.alignment = .leading
        picker.addArrangedSubview(search)
        picker.addArrangedSubview(scroll)
        search.widthAnchor.constraint(equalTo: picker.widthAnchor).isActive = true
        scroll.widthAnchor.constraint(equalTo: picker.widthAnchor).isActive = true
        hint.font = .systemFont(ofSize: NSFont.smallSystemFontSize)
        hint.textColor = .secondaryLabelColor
        close.target = self
        close.action = #selector(dismiss)
        close.keyEquivalent = "\u{1b}"
        apply.target = self
        apply.action = #selector(confirm)
        let buttons = NSStackView(views: [NSView(), close, apply])
        let stack = NSStackView(views: [current, keep, windows, manual, picker, status, hint, buttons])
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 10
        stack.setCustomSpacing(16, after: current)
        stack.setCustomSpacing(16, after: hint)
        stack.edgeInsets = NSEdgeInsets(top: 20, left: 24, bottom: 18, right: 24)
        let width = Self.panelWidth - stack.edgeInsets.left - stack.edgeInsets.right
        for view in [current, picker, status, hint, buttons] as [NSView] {
            view.widthAnchor.constraint(equalToConstant: width).isActive = true
        }
        for label in [current, status, hint] { label.preferredMaxLayoutWidth = width }
        window.contentView = stack
    }

    func show() {
        if !window.isVisible {
            choose(keep)
            window.center()
        }
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool { !applying }
    func windowWillClose(_ notification: Notification) { client.cancelTimeZoneRequest() }
    @objc private func dismiss() { window.performClose(nil) }

    @objc private func choose(_ sender: NSButton) {
        guard !applying else { return }
        client.cancelTimeZoneRequest()
        for button in [keep, windows, manual] { button.state = button === sender ? .on : .off }
        picker.isHidden = sender !== manual
        if sender === windows {
            display(nil, L("Reading the Windows time zone…", "正在读取 Windows 时区…", "Windows の時間帯を取得中…"))
            client.requestWindowsTimeZone { [weak self] zone in
                self?.display(zone, L("Windows time zone unavailable. Connect to a compatible Weims Manager or choose manually.",
                                      "无法读取 Windows 时区。请连接支持此功能的 Weims Manager，或手动选择时区。",
                                      "Windows の時間帯を取得できません。対応する Weims Manager に接続するか、手動で選択してください。"))
            }
        } else if sender === manual {
            rows = GuestTimeZone.rows()
            search.stringValue = ""
            filter()
            window.makeFirstResponder(search)
        } else {
            display(nil, "")
        }
    }

    func controlTextDidChange(_ notification: Notification) { filter() }
    private func filter() {
        let query = search.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        table.deselectAll(nil)
        filtered = rows.filter { $0.matches(query) }
        table.reloadData()
        if !filtered.isEmpty { table.scrollRowToVisible(0) }
        if filtered.count == 1 {
            table.selectRowIndexes(IndexSet(integer: 0), byExtendingSelection: false)
        } else {
            display(nil, filtered.isEmpty ? L("No matching time zones.", "没有匹配的时区。", "該当する時間帯がありません。") : "")
        }
    }

    func numberOfRows(in tableView: NSTableView) -> Int { filtered.count }
    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        let label = NSTextField(labelWithString: filtered[row].title)
        label.lineBreakMode = .byTruncatingTail
        label.toolTip = label.stringValue
        return label
    }

    func tableViewSelectionDidChange(_ notification: Notification) {
        guard manual.state == .on, !applying else { return }
        display(filtered.indices.contains(table.selectedRow) ? filtered[table.selectedRow].zone : nil, "")
    }

    private func display(_ zone: GuestTimeZone?, _ message: String) {
        target = zone
        let now = TimeZone.autoupdatingCurrent.identifier
        current.stringValue = "macOS  ·  " + GuestTimeZone.label(now)
        let same = zone?.matchesCurrent(now) == true
        if same {
            status.stringValue = L("macOS already uses this time zone.", "macOS 已在使用这个时区。", "macOS はすでにこの時間帯です。")
        } else if let zone = zone {
            status.stringValue = L("New time zone  ", "目标时区  ", "新しい時間帯  ") + GuestTimeZone.label(zone.id)
        } else {
            status.stringValue = message
        }
        status.isHidden = status.stringValue.isEmpty
        apply.isEnabled = !applying && zone != nil && !same
        guard let content = window.contentView else { return }
        content.layoutSubtreeIfNeeded()
        // With the picker and status hidden, AppKit's fitting width can omit the trailing inset.
        let size = NSSize(width: Self.panelWidth, height: content.fittingSize.height)
        var frame = window.frameRect(forContentRect: NSRect(origin: .zero, size: size))
        frame.origin = NSPoint(x: window.frame.minX, y: window.frame.maxY - frame.height)
        window.setFrame(frame, display: true)
    }

    /// The Apply button is the only route to an authorization prompt. Do not block the connection
    /// while the user decides, and check the system zone rather than trusting a command's exit code.
    @objc private func confirm() {
        guard !applying, let zone = target else { return }
        if zone.matchesCurrent(TimeZone.autoupdatingCurrent.identifier) { display(zone, ""); return }
        setBusy(true)
        display(nil, L("Waiting for macOS authorization…", "正在等待 macOS 授权…", "macOS の認証を待っています…"))
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let result = zone.apply()
            DispatchQueue.main.async {
                guard let self = self else { return }
                self.setBusy(false)
                NSTimeZone.resetSystemTimeZone()
                self.choose(self.keep)
                if result == .cancelled {
                    self.display(nil, L("Change cancelled.", "已取消更改。", "変更をキャンセルしました。"))
                } else if zone.matchesCurrent(TimeZone.autoupdatingCurrent.identifier) {
                    self.display(nil, L("Time zone updated.", "时区已更新。", "時間帯を変更しました。"))
                } else {
                    self.display(nil, L("Could not verify the change. Check Date & Time in System Settings.",
                                        "未能确认时区更改。请检查“系统设置”中的“日期与时间”。",
                                        "変更を確認できません。「システム設定」の「日付と時刻」を確認してください。"))
                }
            }
        }
    }

    private func setBusy(_ value: Bool) {
        applying = value
        for control in [keep, windows, manual, search, table, close] as [NSControl] { control.isEnabled = !value }
        window.standardWindowButton(.closeButton)?.isEnabled = !value
    }
}

private extension GuestTimeZone {
    enum Result { case completed, cancelled, failed }

    /// Pass the locally validated identifier as an argument to a fixed script. macOS handles the
    /// administrator's credentials. No password, persistent helper or host-supplied command is used.
    func apply() -> Result {
        let process = Process()
        let output = Pipe()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
        process.arguments = ["-e", Self.authorizationScript, id]
        process.standardInput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        process.standardOutput = output
        do { try process.run() } catch { return .failed }
        let result = output.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else { return .failed }
        return String(decoding: result, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines) == "cancelled" ? .cancelled : .completed
    }

    static let authorizationScript = """
        on run argv
            set zoneName to item 1 of argv
            try
                do shell script ("/usr/sbin/systemsetup -settimezone " & quoted form of zoneName) with administrator privileges
                return "done"
            on error number -128
                return "cancelled"
            end try
        end run
        """
}
