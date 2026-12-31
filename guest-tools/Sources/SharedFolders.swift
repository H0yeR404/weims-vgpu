// SPDX-License-Identifier: GPL-2.0-or-later
import Foundation
import NetFS

/// Carries SMB between a port on this Mac's loopback and the host's share server, so that the mounts
/// name this Mac as their server instead of the host's address.
///
/// The reason is what macOS does with a server's address besides using the port it was given. While
/// it mounts, and whenever Finder is asked to show the server, it also tries the standard SMB ports
/// there. At the host's address those ports are not the share server, which has a port of its own, but
/// Windows' own file sharing: every mount then waited 11 to 21 seconds on Windows before it went on, and
/// Finder's entry for the server sat at "Connecting…" for good (measured on macOS 26.7.2). On this
/// Mac's loopback nothing listens on those ports, the attempts are refused at once, and a mount takes
/// a few tenths of a second.
final class Relay {
    /// The host's share port, which changes when the host serves anew; read by the thread that accepts.
    private final class Aim {
        private let lock = NSLock()
        private var port = 0
        func set(_ value: Int) { lock.lock(); port = value; lock.unlock() }
        func get() -> Int { lock.lock(); defer { lock.unlock() }; return port }
    }
    private let aimed = Aim()
    /// The loopback port to mount from.
    let port: Int

    /// Nil when this Mac gives no loopback port to listen on; the folders are then mounted from the host's address.
    init?() {
        // A connection that ends while it is written to must not end the helper.
        signal(SIGPIPE, SIG_IGN)
        // The same port at every start: macOS reconnects a mount by itself, and so finds the relay of a helper
        // that was started again, and the mounts live on. Any free port when another program has that one.
        guard let (listener, port) = Self.open(Self.usualPort) ?? Self.open(0) else { return nil }
        self.port = port
        let aimed = self.aimed
        Thread.detachNewThread {
            while true {
                let inbound = accept(listener, nil, nil)
                if inbound < 0 {
                    // Out of descriptors, or interrupted: neither is a reason to stop accepting for good.
                    if errno != EINTR && errno != ECONNABORTED { usleep(100_000) }
                    continue
                }
                Thread.detachNewThread { Self.carry(inbound, to: aimed.get()) }
            }
        }
    }

    /// Where connections go from now on: the host's share port, or nowhere when there is none.
    func aim(at hostPort: Int) { aimed.set(hostPort > 0 && hostPort <= Int(UInt16.max) ? hostPort : 0) }

    private static let loopback = "127.0.0.1"
    /// One port for each user of this Mac, below the ports the system hands out by itself.
    private static let usualPort = 47000 + Int(getuid() % 1000)

    /// A listening socket on this Mac's loopback, which nothing outside this Mac can connect to, and its port.
    private static func open(_ port: Int) -> (Int32, Int)? {
        let listener = socket(AF_INET, SOCK_STREAM, 0)
        guard listener >= 0 else { return nil }
        // A helper that starts again gets the port although the connections of its last run are not quite gone.
        var on: Int32 = 1
        setsockopt(listener, SOL_SOCKET, SO_REUSEADDR, &on, socklen_t(MemoryLayout<Int32>.size))
        var address = Self.address(loopback, port: port)
        var length = socklen_t(MemoryLayout<sockaddr_in>.size)
        let bound = withUnsafePointer(to: &address) { $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { bind(listener, $0, length) } }
        let named = withUnsafeMutablePointer(to: &address) { $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { getsockname(listener, $0, &length) } }
        guard bound == 0, named == 0, listen(listener, 16) == 0, address.sin_port != 0 else {
            close(listener)
            return nil
        }
        return (listener, Int(UInt16(bigEndian: address.sin_port)))
    }

    private static func address(_ host: String, port: Int) -> sockaddr_in {
        var address = sockaddr_in()
        address.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        address.sin_family = sa_family_t(AF_INET)
        address.sin_port = UInt16(port).bigEndian
        address.sin_addr.s_addr = inet_addr(host)
        return address
    }

    /// One connection, from its acceptance to its end, on a thread of its own with one more for each direction.
    /// Plain blocking sockets on purpose: with the Network framework's callbacks in between, copying a thousand
    /// small files took half as long again as without a relay (19 s against 13 s); this way it takes a fifth
    /// longer (14.7 s against 11.9 s), and large files go as fast as without. A higher scheduling class for the
    /// two threads made no difference that could be told from the noise.
    private static func carry(_ inbound: Int32, to hostPort: Int) {
        let outbound = hostPort > 0 ? socket(AF_INET, SOCK_STREAM, 0) : -1
        guard outbound >= 0 else { close(inbound); return }
        var host = address(hostAddress, port: hostPort)
        let refused = withUnsafePointer(to: &host) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { connect(outbound, $0, socklen_t(MemoryLayout<sockaddr_in>.size)) } }
        guard refused == 0 else {
            close(inbound)
            close(outbound)
            return
        }
        for end in [inbound, outbound] {
            var on: Int32 = 1
            setsockopt(end, IPPROTO_TCP, TCP_NODELAY, &on, socklen_t(MemoryLayout<Int32>.size))
            setsockopt(end, SOL_SOCKET, SO_NOSIGPIPE, &on, socklen_t(MemoryLayout<Int32>.size))
        }
        let directions = DispatchGroup()
        for (from, to) in [(inbound, outbound), (outbound, inbound)] {
            directions.enter()
            Thread.detachNewThread {
                pump(from, to)
                // Either end closing ends both directions; the other thread's read returns on this.
                shutdown(from, SHUT_RDWR)
                shutdown(to, SHUT_RDWR)
                directions.leave()
            }
        }
        directions.wait()
        close(inbound)
        close(outbound)
    }

    /// One direction. The next piece is read only after the last one was written out, so a slow receiver
    /// slows the sender: that is how the host's upload limit reaches macOS.
    private static func pump(_ from: Int32, _ to: Int32) {
        let size = 256 * 1024
        let buffer = UnsafeMutableRawPointer.allocate(byteCount: size, alignment: 16)
        defer { buffer.deallocate() }
        while true {
            let got = recv(from, buffer, size, 0)
            if got < 0 && errno == EINTR { continue }
            guard got > 0 else { return }
            var written = 0
            while written < got {
                let count = send(to, buffer + written, got - written, 0)
                if count < 0 && errno == EINTR { continue }
                guard count > 0 else { return }
                written += count
            }
        }
    }
}

/// The host's shared folders, mounted the way Finder mounts a server: by the system's mount service,
/// under /Volumes, as this user and without root. The host serves them over SMB on a port beside the
/// control port and sends the name and password for it over the control connection. Neither is
/// stored here, and neither is put into a URL.
///
/// They are mounted through the `Relay` and kept out of Finder's sidebar: there Finder would show
/// their server, and a server's entry leads to the standard SMB ports of its address, which are never
/// the host's share server. The user finds the folders through links in a folder of their home instead
/// (see `linksFolder`) and in the helper's menu.
///
/// The mounts are kept equal to what the host last offered. A mount is ours when it is an SMB mount
/// of this user under a name the host made up ("weims-…"), from the relay or from the host's address;
/// that also finds the mounts an earlier run of the helper left behind.
final class SharedFolders {
    /// - hidden: mounted for the helper's own use (the share behind file copy and paste): no link, no menu entry.
    struct Share: Equatable { let name: String; let readOnly: Bool; var hidden = false }
    struct Offer: Equatable { var port = 0; var user = ""; var password = ""; var shares: [Share] = [] }
    typealias Mounted = (name: String, path: String)
    typealias Failed = (name: String, error: String)
    private struct Server: Equatable { let host: String; let port: Int }

    /// How long the host keeps serving after the control connection ended. After that a mount only times out.
    static let grace = 30.0
    /// How long a folder that could not be mounted waits for the next attempt.
    static let retryAfter = 60.0
    /// The folder in the user's home that holds a link to each mounted folder. It is made when there is
    /// something to link and then stays, so that the user can keep it in Finder's sidebar.
    static let linksFolder = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Weims Shared Folders", isDirectory: true)
    private static let loopback = "127.0.0.1"
    // The keys and values of NetFS.h, which are C macros and so do not reach Swift.
    private static let uiOption = "UIOption", noUI = "NoUI", allowLoopback = "AllowLoopback", softMount = "SoftMount", mountFlags = "MountFlags"

    /// Mounting waits for the server, so it happens off the main thread, one request after another.
    private let queue = DispatchQueue(label: "io.weims.guest-tools.shares")
    private let relay = Relay()
    // Main thread: the last offer, whether it is still being worked on, and how that went.
    private var current = Offer()
    private var generation = 0
    private var working = false
    private var mounted: [Mounted] = []
    private var failedAt: Date?
    private var leaving: DispatchWorkItem?
    /// Called on the main thread after each change: what is mounted and where, and what could not be mounted and why.
    var onChange: (([Mounted], [Failed]) -> Void)?

    init() {
        // The time a login may take is counted from here, the helper's start.
        _ = Self.launched
        if let relay = relay { Log.write("shared folders are mounted through 127.0.0.1:\(relay.port)") }
        else { Log.write("no loopback port for shared folders; they are mounted from the host's address, which is slow") }
    }

    /// What the host offers now: mounts what is missing and unmounts what is no longer offered. Main thread.
    func apply(_ offer: Offer) {
        leaving?.cancel()
        leaving = nil
        current = offer
        generation += 1
        working = true
        let mine = generation
        relay?.aim(at: offer.port)
        let server = relay.map { Server(host: Self.loopback, port: $0.port) } ?? Server(host: hostAddress, port: offer.port)
        queue.async { [weak self] in
            guard let self = self else { return }
            // A newer offer is already waiting behind this one.
            guard DispatchQueue.main.sync(execute: { self.generation }) == mine else { return }
            // Reported after every folder, not once at the end. The first report has the mounts that were there already.
            var found: Bool?
            Self.reconcile(offer, from: server) { mounted, failed, done in
                let kept = found ?? !mounted.isEmpty
                found = kept
                DispatchQueue.main.async {
                    guard self.generation == mine else { return }
                    self.mounted = mounted
                    if done {
                        self.working = false
                        self.failedAt = failed.isEmpty ? nil : Date()
                        if kept { self.lookSoon() }
                    }
                    Self.link(mounted.filter { !self.isHidden($0.name) })
                    self.onChange?(mounted, failed)
                }
            }
        }
    }

    /// Whether the host offers a folder of this name for the helper's own use. Main thread.
    func isHidden(_ name: String) -> Bool { current.shares.contains { $0.name == name && $0.hidden } }

    /// Where a folder the host offers is mounted now, if it is. Main thread.
    func mountPath(_ name: String) -> String? { mounted.first { $0.name == name }?.path }

    /// The control connection ended, or there has not been one yet. If the host does not make an offer
    /// within the time it keeps serving, the mounts go: reading from one would block until it times out.
    func hostGone() {
        guard leaving == nil else { return }
        let item = DispatchWorkItem { [weak self] in
            self?.leaving = nil
            self?.apply(Offer())
        }
        leaving = item
        DispatchQueue.main.asyncAfter(deadline: .now() + Self.grace, execute: item)
    }

    /// Before the helper goes: lets go of the mounts while the relay still carries them, and of the links.
    /// Left behind, they would be mounts without a server until macOS gives up on them. Main thread.
    /// When launchd takes the helper out of the session (an uninstall, a new installation over this one), macOS
    /// refuses the unmount with "Operation not permitted": the uninstaller unmounts by itself, and a helper
    /// installed over this one finds the mounts and goes on with them.
    func end() {
        leaving?.cancel()
        leaving = nil
        generation += 1
        current = Offer()
        Self.discard(Self.ours().map { $0.path })
        Self.link([])
    }

    /// Whether the mounts that were there before this run have had their early looks; see `lookSoon`. Main thread.
    private var lookedSoon = false

    /// Mounts that were there before this run are looked at again a few seconds after they were taken over, not
    /// only at the next regular check a quarter of a minute later. After a logout the mounts of the login before
    /// are still listed when the helper starts, and macOS gives them up two or three seconds after that: it cannot
    /// bring their connection back. Without these looks the folders were then missing until the regular check, 15 s
    /// after the helper's start. Once in a run of the helper; what is lost later is found by the regular check.
    private func lookSoon() {
        guard !lookedSoon else { return }
        lookedSoon = true
        for delay in [3.0, 6.0, 10.0] {
            DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in self?.check(lostOnly: true) }
        }
    }

    /// To be called every few seconds while the host is connected. A folder that was mounted and is gone,
    /// because macOS let go of it or somebody unmounted it, is mounted again; one that could not be mounted
    /// is tried again after a while. With `lostOnly` nothing but the first of these is looked for.
    func check(lostOnly: Bool = false) {
        guard !current.shares.isEmpty, !working, leaving == nil else { return }
        let offer = current, expected = mounted.map { $0.path }, mine = generation
        let retry = !lostOnly && (failedAt.map { Date().timeIntervalSince($0) >= Self.retryAfter } ?? false)
        queue.async { [weak self] in
            let present = Self.ours()
            let lost = expected.filter { path in !present.contains { $0.path == path } }
            // A mount that this run has not looked at yet, such as one an earlier run left behind.
            let released = lostOnly ? [] : Self.releaseUnset(present.filter { expected.contains($0.path) })
            guard !lost.isEmpty || !released.isEmpty || retry else { return }
            DispatchQueue.main.async {
                guard let self = self, self.generation == mine, !self.working else { return }
                if !lost.isEmpty { Log.write("no longer mounted: \(lost.joined(separator: ", ")); mounting again") }
                self.apply(offer)
            }
        }
    }

    private static func reconcile(_ offer: Offer, from server: Server, report: ([Mounted], [Failed], Bool) -> Void) {
        var mounted: [Mounted] = []
        var failed: [Failed] = []
        var stale: [String] = []
        for mount in ours() {
            // Kept only when it is hidden from Finder, comes from where mounts are made now and is under the name
            // the host uses now: not one that a helper before the relay made, and not one of an earlier time of serving.
            let offered = mount.hidden && mount.server == server && mount.user == offer.user && offer.shares.contains { $0.name == mount.name }
            if offered, !mounted.contains(where: { $0.name == mount.name }) { mounted.append((mount.name, mount.path)) } else { stale.append(mount.path) }
        }
        discard(stale)
        var wanted = offer.shares.filter { share in !mounted.contains { $0.name == share.name } }
        report(mounted, failed, wanted.isEmpty)
        guard !wanted.isEmpty else { return }
        awaitLogin()
        awaitMountAgent()
        // The waits can take most of a minute, and a mount of the login before does not last that long (see
        // `lookSoon`): what has gone meanwhile is mounted now, with the rest.
        let present = ours()
        mounted.removeAll { kept in !present.contains { $0.path == kept.path } }
        wanted = offer.shares.filter { share in !mounted.contains { $0.name == share.name } }
        // Looked up once, at the first folder that could not be mounted.
        var fileSharingOff: Bool?
        func gaveUp(_ share: Share, _ problem: String, after seconds: String) {
            if fileSharingOff == nil { fileSharingOff = !fileSharingOn() }
            let off = fileSharingOff == true
            failed.append((share.name, off ? problem + " " + fileSharingHint : problem))
            Log.write("could not mount shared folder \"\(share.name)\" after \(seconds) s: \(problem)" + (off ? "; this Mac's File Sharing is off" : ""))
        }
        var fresh: [(share: Share, path: String, since: Date)] = []
        // One after another: two requests at once took the mount service longer than two in a row.
        for share in wanted {
            let started = Date()
            let (path, problem) = mount(share, offer, from: server)
            let seconds = String(format: "%.1f", Date().timeIntervalSince(started))
            if let path = path {
                mounted.append((share.name, path))
                fresh.append((share, path, Date()))
                Log.write("mounted shared folder \"\(share.name)\"\(share.readOnly ? " read-only" : "") at \(path) in \(seconds) s")
            } else {
                gaveUp(share, problem, after: seconds)
            }
            report(mounted, failed, false)
        }
        // The folders are in use from here on. Whether macOS has set each of them up is looked at behind that.
        for made in fresh {
            let started = Date()
            let (path, problem) = settled(made.share, offer, from: server, at: made.path, since: made.since)
            guard path != made.path else { continue }
            if let path = path, let index = mounted.firstIndex(where: { $0.name == made.share.name }) {
                mounted[index] = (made.share.name, path)
            } else {
                mounted.removeAll { $0.name == made.share.name }
                gaveUp(made.share, problem, after: String(format: "%.1f", Date().timeIntervalSince(started)))
            }
            report(mounted, failed, false)
        }
        report(mounted, failed, true)
    }

    /// Added to the reason a folder could not be mounted, shown in Manager and in the menu, while this Mac's own
    /// File Sharing is off.
    static let fileSharingHint = L("“System Settings → General → Sharing → File Sharing” is off.", "“系统设置 → 通用 → 共享 → 文件共享”没开。", "「システム設定」→「一般」→「共有」→「ファイル共有」がオフです。")

    /// Whether this Mac serves files over SMB itself (System Settings → General → Sharing → File Sharing): launchd
    /// then listens on port 445 of the loopback. The connection is closed at once, before anything is sent.
    private static func fileSharingOn() -> Bool {
        let probe = socket(AF_INET, SOCK_STREAM, 0)
        guard probe >= 0 else { return true }
        defer { close(probe) }
        var on: Int32 = 1
        setsockopt(probe, SOL_SOCKET, SO_NOSIGPIPE, &on, socklen_t(MemoryLayout<Int32>.size))
        var address = sockaddr_in()
        address.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        address.sin_family = sa_family_t(AF_INET)
        address.sin_port = UInt16(445).bigEndian
        address.sin_addr.s_addr = inet_addr(loopback)
        return withUnsafePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { connect(probe, $0, socklen_t(MemoryLayout<sockaddr_in>.size)) }
        } == 0
    }

    private static var leavingPaths = Set<String>()
    private static let leavingLock = NSLock()

    /// Unmounts by force, each mount on a thread of its own, and returns when they are gone or after ten
    /// seconds. Forced because the server behind them is gone or serves something else by now, so there is
    /// nothing to wait for. Waited for that long because a mount on its way out keeps its place under /Volumes
    /// and the new one of that name is then given another ("Work-1"); they usually go within six seconds. Not
    /// waited for to the end because macOS once took 48 seconds to let go of a mount whose server no longer
    /// listened, and the folders that are offered now should not wait for that.
    private static func discard(_ paths: [String]) {
        let gone = DispatchGroup()
        for path in paths {
            leavingLock.lock()
            let first = leavingPaths.insert(path).inserted
            leavingLock.unlock()
            guard first else { continue }
            gone.enter()
            Thread.detachNewThread {
                // macOS lets go of a soft mount by itself once its server is gone; then there is nothing left to unmount.
                if unmount(path, MNT_FORCE) == 0 { Log.write("unmounted \(path)") }
                else if errno != ENOENT && errno != EINVAL { Log.write("could not unmount \(path): \(String(cString: strerror(errno)))") }
                leavingLock.lock()
                leavingPaths.remove(path)
                leavingLock.unlock()
                gone.leave()
            }
        }
        _ = gone.wait(timeout: .now() + 10)
    }

    private static func mount(_ share: Share, _ offer: Offer, from server: Server) -> (path: String?, problem: String) {
        var address = URLComponents()
        address.scheme = "smb"
        address.host = server.host
        address.port = server.port
        address.path = "/" + share.name
        guard let url = address.url else { return (nil, "the name cannot be put into an address") }
        // Never ask the user for anything: the name and password come from the host. The server is this Mac's
        // loopback when the relay is in use, which the mount service wants to be told is meant.
        let open: NSMutableDictionary = [uiOption: noUI, allowLoopback: true]
        // Soft: when the host stops answering, reads and writes fail after a timeout instead of hanging for good.
        // Not for browsing: Finder then leaves the mount, and with it its server, out of the sidebar.
        let options: NSMutableDictionary = [softMount: true, mountFlags: Int(MNT_DONTBROWSE | (share.readOnly ? MNT_RDONLY : 0))]
        var points: Unmanaged<CFArray>?
        let status = NetFSMountURLSync(url as CFURL, nil, offer.user as CFString, offer.password as CFString,
                                       open as CFMutableDictionary, options as CFMutableDictionary, &points)
        let paths = points?.takeRetainedValue() as? [String] ?? []
        if (status == 0 || status == EEXIST), let path = paths.first { return (path, "") }
        if status > 0 { return (nil, "\(String(cString: strerror(status))) (\(status))") }
        return (nil, "the mount service answered \(status)")
    }

    // MARK: A login that is not finished

    /// When this run of the helper began, and for how long after that a login may still be going on.
    private static let launched = Date()
    private static let loginTime = 20.0

    /// Waits while the login that started the helper is still being finished.
    ///
    /// The login window's agent, `SecurityAgent` of the user `_securityagent`, stays for some seconds after the
    /// user's programs have started. Folders mounted in that time were the ones macOS left without their table
    /// (see `fileManagerStatus`): in four logins of four that mounted then, and in none of fourteen that mounted
    /// later. Mostly there is nothing to wait for, because the host is usually found only after that time.
    private static func awaitLogin() {
        guard loginAgentRunning() else { return }
        let began = Date()
        while Date().timeIntervalSince(launched) < loginTime, loginAgentRunning() { usleep(200_000) }
        Log.write(String(format: "waited %.1f s for the login to be finished before mounting", Date().timeIntervalSince(began)))
    }

    /// Whether a program named SecurityAgent runs as the user the login window's agent runs as.
    private static func loginAgentRunning() -> Bool {
        guard Date().timeIntervalSince(launched) < loginTime, let agent = getpwnam("_securityagent") else { return false }
        return programs(of: agent.pointee.pw_uid).contains { $0.name == "SecurityAgent" }
    }

    /// The programs that run as a user, from the kernel's list: process number and name.
    private static func programs(of user: uid_t) -> [(pid: pid_t, name: String)] {
        var name: [Int32] = [CTL_KERN, KERN_PROC, KERN_PROC_UID, Int32(bitPattern: user)]
        var size = 0
        guard sysctl(&name, 4, nil, &size, nil, 0) == 0, size > 0 else { return [] }
        // With room for programs started meanwhile.
        let room = size / MemoryLayout<kinfo_proc>.stride + 8
        var list = [kinfo_proc](repeating: kinfo_proc(), count: room)
        size = room * MemoryLayout<kinfo_proc>.stride
        guard sysctl(&name, 4, &list, &size, nil, 0) == 0 else { return [] }
        return list.prefix(size / MemoryLayout<kinfo_proc>.stride).map { ($0.kp_proc.p_pid, text($0.kp_proc.p_comm)) }
    }

    // MARK: A mount agent of another login

    /// How long the wait for another login's mount agent lasts at most. The agent goes 60 s after it was last asked;
    /// one that is still there after this time is being asked by somebody else again and again.
    private static let agentTime = 70.0

    /// Waits while macOS's mount agent is running in another login's session than the helper's.
    ///
    /// macOS mounts through an agent of its own, `NetAuthSysAgent`. There is one for each user, not one for each
    /// login: it is started when a mount is asked for and goes by itself 60 s after its last request, so it can
    /// outlive a logout. It moves into the session of whoever asks it, but the name and password it is given for
    /// a server stay where only the session of its first request finds them. Asked from another login, as after
    /// a logout and a login within that minute, it therefore answers every mount with "Authentication error (80)",
    /// before anything but the protocol's first exchange has reached the server. And each such request keeps it
    /// for another 60 s: asked at once, the folders came 75 to 105 s after the login, and a helper that asked again
    /// every 0.3 s was refused for as long as it asked. So the helper does not ask while such an agent is there.
    /// It looks at the list of programs four times a second, which asks nothing of the agent, and mounts when the
    /// agent has gone: in the tests the first folder was there half a second after the agent's end. Seen on
    /// macOS 26.7.2; docs/validation.md has the measurements.
    ///
    /// An agent in the helper's own session is left to do its work: it is the one that this login started, also
    /// when the helper itself was started anew meanwhile. Where macOS does not say which session a program is in,
    /// nothing is waited for.
    private static func awaitMountAgent() {
        guard let mine = session(of: getpid()) else { return }
        func others() -> [pid_t] {
            programs(of: getuid()).filter { $0.name == "NetAuthSysAgent" }.map { $0.pid }.filter { agent in session(of: agent).map { $0 != mine } ?? false }
        }
        var left = others()
        guard !left.isEmpty else { return }
        let began = Date()
        Log.write("macOS's mount agent of another login is still running (process \(left.map { String($0) }.joined(separator: ", "))) and would refuse the folders; they are mounted when it has gone, which takes a minute at most")
        while !left.isEmpty, Date().timeIntervalSince(began) < agentTime {
            usleep(250_000)
            left = others()
        }
        Log.write(String(format: "waited %.1f s: ", Date().timeIntervalSince(began)) + (left.isEmpty ? "no mount agent of another login is running any more" : "that mount agent is still running, and the folders are asked for all the same"))
    }

    /// The login session (audit session) a program of this user is in; nil when macOS will not say.
    private static func session(of pid: pid_t) -> Int32? {
        var task: mach_port_name_t = 0
        guard task_name_for_pid(mach_task_self_, pid, &task) == KERN_SUCCESS else { return nil }
        defer { mach_port_deallocate(mach_task_self_, task) }
        // An audit token is eight numbers; the seventh is the session.
        var token = audit_token_t()
        var count = mach_msg_type_number_t(MemoryLayout<audit_token_t>.size / MemoryLayout<natural_t>.size)
        let status = withUnsafeMutablePointer(to: &token) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) { task_info(task, task_flavor_t(TASK_AUDIT_TOKEN), $0, &count) }
        }
        return status == KERN_SUCCESS ? Int32(bitPattern: token.val.6) : nil
    }

    // MARK: A volume macOS did not set up

    /// How old a mount is before the File Manager is asked about it. The programs of macOS that ask by themselves
    /// do so within a few thousandths of a second of the mount; the helper looks at what they left.
    private static let lookAfter = 0.5
    /// How often a folder that macOS did not set up is mounted again in a row.
    private static let mendTries = 3
    /// How long this run has to know a mount it did not make before it looks at it.
    private static let lookAtFound = 10.0
    /// The File Manager's answer for a volume it could not set up: `ioErr`.
    private static let notSetUp: Int32 = -36
    /// The mounts that need no further look, each by its place and device number, and when this run first saw
    /// each of the others. Used on the mounting queue only.
    private static var judged = Set<String>()
    private static var firstSeen: [String: Date] = [:]
    /// The folders, by name, that stayed without their table through a whole row of mounts.
    private static var unmended = Set<String>()

    /// `FSPathMakeRef`, the File Manager's "do you know this path". Looked up by name: it has been deprecated
    /// since macOS 10.8, and where it is gone some day nothing is checked.
    private typealias PathToRef = @convention(c) (UnsafePointer<UInt8>, UnsafeMutableRawPointer, UnsafeMutablePointer<UInt8>?) -> Int32
    private static let pathToRef: PathToRef? = {
        // RTLD_DEFAULT, which is a C macro: every image the helper has loaded; AppKit brings Core Services with it.
        guard let symbol = dlsym(UnsafeMutableRawPointer(bitPattern: -2), "FSPathMakeRef") else { return nil }
        return unsafeBitCast(symbol, to: PathToRef.self)
    }()

    /// What the File Manager of macOS says to the volume mounted at `path`: 0 when it knows it, and also when
    /// there is nothing to ask about.
    ///
    /// Finder, aliases and AppleScript find files on a volume that has no lasting file numbers of its own, such as
    /// an SMB share, through a table the File Manager keeps for the volume. A volume that is mounted while a login
    /// is still being finished is sometimes left without that table: `loginwindow` asks about the new volume about
    /// a thousandth of a second after it is announced, fails with error -36, and from then on every question about
    /// the volume gets the same error, in every program of the user, until the volume is unmounted. Finder then
    /// shows the folder empty and will not copy into it (-8060), an alias cannot be made (-1700), although every
    /// file can be read by its path. Seen on macOS 26.7.2; mounting again is the one cure found. Why `loginwindow`
    /// fails is not known. docs/validation.md has what was measured.
    private static func fileManagerStatus(_ path: String) -> Int32 {
        guard let pathToRef = pathToRef else { return 0 }
        // Gone again, or something else by now: nothing to judge, and nothing to mount again for.
        var info = statfs()
        guard statfs(path, &info) == 0, text(info.f_fstypename) == "smbfs", text(info.f_mntonname) == path else { return 0 }
        // An FSRef is 80 bytes that mean nothing outside the File Manager.
        var ref = [UInt8](repeating: 0, count: 80)
        return path.utf8CString.withUnsafeBufferPointer { text in
            text.baseAddress!.withMemoryRebound(to: UInt8.self, capacity: text.count) { pathToRef($0, &ref, nil) }
        }
    }

    /// A folder this run mounted at `since`, looked at once it is old enough and mounted again while macOS has not
    /// set it up. It is unmounted by force like any mount of ours: Finder cannot have shown anything in it, and
    /// what a program did in it by path in its first second is the price.
    private static func settled(_ share: Share, _ offer: Offer, from server: Server, at first: String, since: Date) -> (path: String?, problem: String) {
        var path = first, made = since
        for attempt in 0...mendTries {
            let wait = lookAfter - Date().timeIntervalSince(made)
            if wait > 0 { usleep(useconds_t(wait * 1_000_000)) }
            let status = fileManagerStatus(path)
            if status != notSetUp {
                if attempt > 0 { Log.write("\"\(share.name)\" at \(path) is set up now") }
                // Any other answer is not this fault, and mounting again is no cure for it.
                if status != 0 { Log.write("the File Manager answers \(status) for \"\(share.name)\" at \(path)") }
                judged.insert(key(path))
                unmended.remove(share.name)
                return (path, "")
            }
            guard attempt < mendTries else { break }
            Log.write("macOS did not set up \"\(share.name)\" at \(path) (File Manager error \(status)): Finder would show it empty. Mounting it again, \(attempt + 1) of \(mendTries)")
            discard([path])
            awaitGone(path)
            let (again, problem) = mount(share, offer, from: server)
            guard let next = again else { return (nil, problem) }
            path = next
            made = Date()
        }
        if unmended.insert(share.name).inserted {
            // Not judged: it is looked at once more when the helper checks its mounts, which is after the login.
            Log.write("\"\(share.name)\" at \(path) is still not set up after \(mendTries) mounts. It is looked at once more in a while; its files can be used by path meanwhile")
            firstSeen[key(path)] = Date()
        } else {
            Log.write("\"\(share.name)\" at \(path) is still not set up and is left as it is: its files can be used by path, Finder may show it empty")
            judged.insert(key(path))
        }
        return (path, "")
    }

    /// Looks at the mounts this run has not judged yet and has known for a while: one that an earlier run left
    /// behind, or one that would not come right at a login. A mount that macOS did not set up is unmounted and its
    /// place returned, to be mounted again. Without force, and once: where a file is open or a program works in the
    /// folder, it stays as it is.
    private static func releaseUnset(_ mounts: [Existing]) -> [String] {
        var released: [String] = []
        let now = Date()
        for mount in mounts {
            let key = mount.path + "\n" + String(mount.device)
            guard !judged.contains(key) else { continue }
            guard let since = firstSeen[key] else { firstSeen[key] = now; continue }
            guard now.timeIntervalSince(since) >= lookAtFound else { continue }
            judged.insert(key)
            firstSeen[key] = nil
            let status = fileManagerStatus(mount.path)
            guard status == notSetUp else { unmended.remove(mount.name); continue }
            guard unmount(mount.path, 0) == 0 else {
                Log.write("macOS did not set up \"\(mount.name)\" at \(mount.path) (File Manager error \(status)), and it is in use (\(String(cString: strerror(errno)))): left as it is. Finder may show it empty until it is mounted again")
                continue
            }
            Log.write("macOS did not set up \"\(mount.name)\" at \(mount.path) (File Manager error \(status)): unmounted, to be mounted again")
            awaitGone(mount.path)
            released.append(mount.path)
        }
        return released
    }

    /// A mount by its place and device number: mounted again at the same place it is another one.
    private static func key(_ path: String) -> String {
        var info = statfs()
        return path + "\n" + (statfs(path, &info) == 0 ? String(info.f_fsid.val.0) : "")
    }

    /// After an unmount the system takes the folder's place under /Volumes away a moment later, and a mount made
    /// before that is given another name ("Work-1").
    private static func awaitGone(_ path: String) {
        var info = stat()
        for _ in 0..<60 {
            if lstat(path, &info) != 0 { return }
            usleep(50_000)
        }
    }

    /// Makes the folder of links say what is mounted: a link for each mounted folder, and none of ours that
    /// leads to a folder that is no longer mounted. Only links into /Volumes are ever removed or replaced;
    /// whatever else is in the folder is the user's.
    private static func link(_ mounted: [Mounted]) {
        let files = FileManager.default
        if !mounted.isEmpty { try? files.createDirectory(at: linksFolder, withIntermediateDirectories: true) }
        guard let present = try? files.contentsOfDirectory(atPath: linksFolder.path) else { return }
        for name in present {
            let path = linksFolder.appendingPathComponent(name).path
            guard let target = try? files.destinationOfSymbolicLink(atPath: path), target.hasPrefix("/Volumes/") else { continue }
            if !mounted.contains(where: { $0.name == name && $0.path == target }) { try? files.removeItem(atPath: path) }
        }
        for mount in mounted {
            let path = linksFolder.appendingPathComponent(mount.name).path
            // Anything still there under that name is the right link or the user's own.
            if (try? files.attributesOfItem(atPath: path)) != nil { continue }
            do { try files.createSymbolicLink(atPath: path, withDestinationPath: mount.path) }
            catch { Log.write("could not make the link \(path): \(error.localizedDescription)") }
        }
    }

    private struct Existing { let server: Server; let user: String; let name: String; let path: String; let hidden: Bool; let device: Int32 }

    /// This user's SMB mounts under a name the host made up, from the relay or from the host's address.
    private static func ours() -> [Existing] {
        // Into a buffer of our own, with room for mounts made meanwhile: this is called from more than one thread.
        let room = Int(max(getfsstat(nil, 0, MNT_NOWAIT), 0)) + 8
        let entries = UnsafeMutablePointer<statfs>.allocate(capacity: room)
        defer { entries.deallocate() }
        let count = Int(max(getfsstat(entries, Int32(room * MemoryLayout<statfs>.stride), MNT_NOWAIT), 0))
        var result: [Existing] = []
        for index in 0..<count {
            let entry = entries[index]
            guard entry.f_owner == getuid(), text(entry.f_fstypename) == "smbfs" else { continue }
            // "//weims-1a2b3c4d@127.0.0.1:52011/Work%20Files"
            guard let from = URLComponents(string: "smb:" + text(entry.f_mntfromname)), let host = from.host, host == loopback || host == hostAddress,
                  let user = from.user, user.hasPrefix("weims-"), let port = from.port, from.path.count > 1 else { continue }
            result.append(Existing(server: Server(host: host, port: port), user: user, name: String(from.path.dropFirst()),
                                   path: text(entry.f_mntonname), hidden: entry.f_flags & UInt32(MNT_DONTBROWSE) != 0, device: entry.f_fsid.val.0))
        }
        return result
    }

    /// A fixed-size C string of a system structure, which Swift sees as a tuple of bytes.
    private static func text<T>(_ field: T) -> String {
        withUnsafeBytes(of: field) { String(decoding: $0.prefix { $0 != 0 }, as: UTF8.self) }
    }
}
