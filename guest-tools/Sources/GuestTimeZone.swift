// SPDX-License-Identifier: GPL-2.0-or-later
import Foundation

/// Only a name from the guest's own list can reach systemsetup. Neither search text nor a
/// broker-supplied string is a command. macOS lists the zero-offset zone as GMT.
struct GuestTimeZone: Equatable {
    // Windows ICU and Foundation may expose different names for the same IANA link.
    // Use the spelling in the guest's list. Never infer a city from a UTC offset.
    // https://data.iana.org/time-zones/tzdb/backward
    private static let aliases: [String: String] = {
        let known = Set(TimeZone.knownTimeZoneIdentifiers)
        var result = ["UTC": "GMT", "Etc/UTC": "GMT", "Etc/GMT": "GMT"]
        for (old, new) in [("America/Indianapolis", "America/Indiana/Indianapolis"),
                           ("America/Buenos_Aires", "America/Argentina/Buenos_Aires"),
                           ("America/Godthab", "America/Nuuk"), ("Asia/Calcutta", "Asia/Kolkata"),
                           ("Asia/Katmandu", "Asia/Kathmandu"), ("Asia/Rangoon", "Asia/Yangon"),
                           ("Europe/Kiev", "Europe/Kyiv")] {
            if known.contains(new) { result[old] = new }
            else if known.contains(old) { result[new] = old }
        }
        return result
    }()
    private static let names = Set(TimeZone.knownTimeZoneIdentifiers).subtracting(aliases.keys).union(["GMT"])
    let id: String

    init?(_ name: String?) {
        guard let name = name, name.utf8.count <= 128 else { return nil }
        let key = Self.aliases[name] ?? name
        guard let index = Self.names.firstIndex(of: key) else { return nil }
        id = Self.names[index]
    }

    func matchesCurrent(_ current: String) -> Bool { self == GuestTimeZone(current) }

    static func label(_ id: String, at date: Date = Date()) -> String {
        guard let zone = TimeZone(identifier: id) else { return id }
        let minutes = zone.secondsFromGMT(for: date) / 60
        let offset = String(format: "%02d:%02d", abs(minutes) / 60, abs(minutes) % 60)
        return "\(id)  (UTC\(minutes < 0 ? "-" : "+")\(offset))"
    }

    struct Row {
        let zone: GuestTimeZone
        let title: String
        let searchTerms: String
        let offsetMinutes: Int

        // A signed hour means exactly that offset, even when the label is zero-padded.
        private static let offsetQuery = #/(?i)(?:UTC|GMT)?([+−-])([0-9]{1,2})(?::([0-9]{2}))?/#

        func matches(_ query: String) -> Bool {
            if let (_, sign, hours, minutes) = query.wholeMatch(of: Self.offsetQuery)?.output,
               let h = Int(hours), let m = Int(minutes ?? "0") {
                return m < 60 && offsetMinutes == (sign == "+" ? 1 : -1) * (h * 60 + m)
            }
            return query.isEmpty || title.localizedStandardContains(query) || searchTerms.localizedStandardContains(query)
        }
    }

    static func rows(locale: Locale = .current, at date: Date = Date()) -> [Row] {
        let city = DateFormatter()
        city.locale = locale
        city.dateFormat = "VVV" // Localized exemplar city.
        return names.sorted().compactMap { name in
            guard let zone = GuestTimeZone(name), let tz = TimeZone(identifier: name) else { return nil }
            city.timeZone = tz
            let place = city.string(from: date)
            let prefix = place.isEmpty || name == "GMT" ? "" : "\(place)  ·  "
            let title = prefix + label(name, at: date)
            let alternate = aliases.filter { $0.value == name }.keys.joined(separator: " ")
            let spaced = "\(name) \(alternate)".replacingOccurrences(of: "_", with: " ")
            let standard = tz.localizedName(for: .standard, locale: locale) ?? ""
            return Row(zone: zone, title: title, searchTerms: "\(alternate) \(spaced) \(standard)",
                       offsetMinutes: tz.secondsFromGMT(for: date) / 60)
        }
    }
}

/// One outstanding, user-initiated query. Ignore unsolicited, late and repeated replies.
final class WindowsTimeZoneRequest {
    private var pending: (id: String, reply: (GuestTimeZone?) -> Void)?

    func begin(_ reply: @escaping (GuestTimeZone?) -> Void) -> String {
        let id = UUID().uuidString
        pending = (id, reply)
        return id
    }

    func receive(id: String?, name: String?) {
        guard let query = pending, query.id == id else { return }
        pending = nil
        query.reply(GuestTimeZone(name))
    }

    func disconnect() { receive(id: pending?.id, name: nil) }
    func cancel() { pending = nil }
}

/// The panel owns one local authorization process at a time. All changes to pending
/// happen on the main queue. A closed panel must never receive an old result.
final class TimeZoneChange {
    enum Result { case completed, cancelled, failed, timedOut }
    private var pending: Process?
    var isWaiting: Bool { pending != nil }

    func start(_ process: Process, timeout: TimeInterval = 120, completion: @escaping (Result) -> Void) {
        guard pending == nil else { return }
        let output = Pipe()
        process.standardInput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        process.standardOutput = output
        process.terminationHandler = { [weak self] finished in
            let result = Self.result(of: finished, output: output)
            DispatchQueue.main.async { [weak self] in
                guard let self = self, self.pending === finished else { return }
                self.pending = nil
                completion(result)
            }
        }
        pending = process
        do {
            try process.run()
        } catch {
            pending = nil
            completion(.failed)
            return
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + timeout) { [weak self, weak process] in
            guard let self = self, let process = process, self.pending === process else { return }
            self.stopWaiting()
            completion(.timedOut)
        }
    }

    func stopWaiting() {
        let process = pending
        pending = nil
        // Stopping osascript cannot undo a change already authorized in macOS.
        if let process = process, process.isRunning { process.terminate() }
    }

    private static func result(of process: Process, output: Pipe) -> Result {
        guard process.terminationStatus == 0 else { return .failed }
        // The fixed script prints one short word. A descendant might still hold
        // the pipe open after osascript exits, so never wait for EOF.
        let fd = output.fileHandleForReading.fileDescriptor
        guard fcntl(fd, F_SETFL, O_NONBLOCK) == 0 else { return .failed }
        // FileHandle.read(upToCount:) can retry a short read and lose the
        // token on EAGAIN. One read is enough after the process has exited.
        var bytes = [UInt8](repeating: 0, count: 32)
        let count = read(fd, &bytes, bytes.count)
        guard count > 0 else { return .failed }
        switch String(decoding: bytes.prefix(count), as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines) {
        case "cancelled": return .cancelled
        case "done": return .completed
        default: return .failed
        }
    }
}
