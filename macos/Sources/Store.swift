// 설정과 페어 키 저장 — DESIGN.md 6.3.
// config.json 에는 비밀이 없다. 페어 키는 소유자만 읽을 수 있는(0600) pair.key 에 둔다.
import Foundation

final class Store {
    private let dir: URL
    private let lock = NSLock()
    private var key: [UInt8]?

    private(set) var id: [UInt8] = []
    private(set) var name = ""
    private(set) var peerId: [UInt8]?
    private(set) var peerName: String?
    /// 마지막으로 연결됐던 "ip:port".
    private(set) var lastHost: String?
    /// 사용자가 직접 적는 주소 (브로드캐스트가 막힌 네트워크용).
    private(set) var peerHost: String?
    /// 상대가 복사한 텍스트를 받았을 때 알림을 띄울지.
    private(set) var notify = true

    private var configURL: URL { dir.appendingPathComponent("config.json") }
    private var keyURL: URL { dir.appendingPathComponent("pair.key") }

    static var defaultDir: URL {
        if let d = ProcessInfo.processInfo.environment["CLIPA_DIR"], !d.isEmpty { return URL(fileURLWithPath: d) }
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        return base.appendingPathComponent("Clipa")
    }

    init(dir: URL) {
        self.dir = dir
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        load()
        if id.count != Proto.idLen {
            id = Proto.randomBytes(Proto.idLen)
            if name.isEmpty { name = Host.current().localizedName ?? "Mac" }
            save()
        }
        if name.isEmpty { name = Host.current().localizedName ?? "Mac" }
    }

    private func load() {
        guard let data = try? Data(contentsOf: configURL),
              let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return }
        func str(_ k: String) -> String? {
            guard let s = obj[k] as? String, !s.isEmpty else { return nil }
            return s
        }
        id = str("id").flatMap(Proto.unhex) ?? []
        name = str("name") ?? ""
        peerId = str("peer_id").flatMap(Proto.unhex)
        if let p = peerId, p.count != Proto.idLen { peerId = nil }
        peerName = str("peer_name")
        lastHost = str("last_host")
        peerHost = str("peer_host")
        notify = obj["notify"] as? Bool ?? true
    }

    private func save() {
        let obj: [String: Any] = [
            "id": Proto.hex(id),
            "name": name,
            "peer_id": peerId.map(Proto.hex) ?? "",
            "peer_name": peerName ?? "",
            "last_host": lastHost ?? "",
            "peer_host": peerHost ?? "",
            "notify": notify,
        ]
        guard let data = try? JSONSerialization.data(withJSONObject: obj, options: [.prettyPrinted, .sortedKeys]) else { return }
        try? data.write(to: configURL, options: .atomic)
    }

    func loadPairKey() -> [UInt8]? {
        lock.lock(); defer { lock.unlock() }
        if let k = key { return k }
        if let d = try? Data(contentsOf: keyURL), d.count == Proto.keyLen { key = Array(d) }
        return key
    }

    func savePairing(peerId: [UInt8], peerName: String, key: [UInt8], host: String) {
        lock.lock(); defer { lock.unlock() }
        // 처음부터 0600 으로 만든다 (쓰고 나서 권한을 바꾸면 잠깐 다른 사용자가 읽을 수 있다).
        try? FileManager.default.removeItem(at: keyURL)
        FileManager.default.createFile(atPath: keyURL.path, contents: Data(key), attributes: [.posixPermissions: 0o600])
        self.key = key
        self.peerId = peerId
        self.peerName = peerName
        self.lastHost = host
        save()
    }

    func clearPairing() {
        lock.lock(); defer { lock.unlock() }
        key = nil
        peerId = nil
        peerName = nil
        lastHost = nil
        try? FileManager.default.removeItem(at: keyURL)
        save()
    }

    func setNotify(_ on: Bool) {
        lock.lock(); defer { lock.unlock() }
        notify = on
        save()
    }

    func setLastHost(_ host: String) {
        lock.lock(); defer { lock.unlock() }
        if lastHost == host { return }
        lastHost = host
        save()
    }
}
