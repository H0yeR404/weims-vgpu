// SPDX-License-Identifier: GPL-2.0-or-later
#if arch(arm64)
import AppKit

/// Owns the integrated event tap on AppKit's main run loop. A VM can use
/// the fix offline. The choice belongs to this macOS account alone.
final class WindowDragMenu: NSObject, NSMenuDelegate {
    private let key = "WindowDragEnabled"
    private let legacy = "io.github.H0yeR404.WeimsWindowDrag"
    private let toggle = NSMenuItem(title: L("Bypass window snapping", "拖动标题栏时绕过吸附", "タイトルバーのドラッグ時に吸着を無効化"),
                                    action: #selector(change), keyEquivalent: "")
    private let hint = NSMenuItem(title: "", action: nil, keyEquivalent: "")
    private let conflict = L("Turn off the standalone Weims Window Drag first.",
                             "请先停用独立版 Weims Window Drag。", "先に単体版の Weims Window Drag を停止してください。")
    private let permission = L("Allow Weims Guest Tools in Accessibility, then click again.",
                               "在辅助功能中允许 Weims Guest Tools，再点一次。", "アクセシビリティで Weims Guest Tools を許可し、もう一度クリックしてください。")

    private var standalone: Bool {
        let agent = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/LaunchAgents/\(legacy).plist")
        return FileManager.default.fileExists(atPath: agent.path) ||
            !NSRunningApplication.runningApplications(withBundleIdentifier: legacy).isEmpty
    }

    func install(in menu: NSMenu) {
        guard ProcessInfo.processInfo.operatingSystemVersion.majorVersion == 27 else { return }
        toggle.target = self
        hint.isEnabled = false
        menu.addItem(toggle)
        menu.addItem(hint)
        menu.delegate = self
        NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(launched(_:)),
            name: NSWorkspace.didLaunchApplicationNotification, object: nil)
        if UserDefaults.standard.bool(forKey: key) { enable(prompt: false) }
        else { refresh() }
    }

    @objc private func launched(_ notification: Notification) {
        let app = notification.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
        if app?.bundleIdentifier == legacy {
            WeimsDragStop()
            refresh(conflict)
        }
    }

    func menuWillOpen(_ menu: NSMenu) {
        if toggle.state == .on && !WeimsDragRunning() {
            WeimsDragStop()
            refresh(permission)
        } else if standalone {
            WeimsDragStop()
            refresh(conflict)
        } else if hint.title == conflict {
            refresh()
        }
    }

    private func refresh(_ problem: String = "") {
        toggle.state = WeimsDragRunning() ? .on : .off
        hint.title = problem
        hint.isHidden = problem.isEmpty
    }

    @objc private func change() {
        if WeimsDragRunning() {
            UserDefaults.standard.removeObject(forKey: key)
            WeimsDragStop()
            refresh()
        } else {
            enable(prompt: true)
        }
    }

    private func enable(prompt: Bool) {
        if standalone { refresh(conflict); return }
        let result = WeimsDragStart(prompt)
        if result == WeimsDragOK {
            UserDefaults.standard.set(true, forKey: key)
            refresh()
        } else if result == WeimsDragNeedsAccess {
            refresh(permission)
        } else {
            refresh(L("Could not enable window dragging. Reopen Guest Tools.",
                      "未能启用拖窗修复，请重新打开 Guest Tools。", "有効にできません。Guest Tools を開き直してください。"))
        }
    }
}
#endif
