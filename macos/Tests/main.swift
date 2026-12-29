// macOS 구현 검증. 맥에서:  ./test.sh
//   1) protocol/vectors.json 과 바이트 단위로 일치하는지 (Windows 구현과의 호환성)
//   2) 같은 맥 안에서 두 Node 가 페어링하고 주고받는지
import Foundation

var failures = 0

func check(_ ok: Bool, _ what: String) {
    print((ok ? "  ok   " : "  FAIL ") + what)
    if !ok { failures += 1 }
}

func until(_ ms: Int = 3000, _ cond: () -> Bool) -> Bool {
    var t = 0
    while t < ms {
        if cond() { return true }
        usleep(20_000)
        t += 20
    }
    return cond()
}

// ── 벡터 ────────────────────────────────────────────────────────────────
func verifyVectors(_ path: String) {
    guard let data = FileManager.default.contents(atPath: path),
          let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
        check(false, "read \(path)")
        return
    }
    func B(_ v: [String: Any], _ k: String) -> [UInt8] { Proto.unhex(v[k] as? String ?? "") ?? [] }
    func S(_ v: [String: Any], _ k: String) -> String { v[k] as? String ?? "" }
    func N(_ v: [String: Any], _ k: String) -> UInt64 { (v[k] as? NSNumber)?.uint64Value ?? 0 }

    for (i, v) in (root["handshakes"] as? [[String: Any]] ?? []).enumerated() {
        let mode = UInt8(N(v, "mode"))
        guard let c = try? Ecdh(d: B(v, "c_priv")), let s = try? Ecdh(d: B(v, "s_priv")) else {
            check(false, "handshake #\(i): import keys")
            continue
        }
        let commit = Proto.commit(pub: c.pub, nonce: B(v, "c_nonce"))
        let hello = Proto.buildHello(mode: mode, id: B(v, "c_id"), commit: commit, name: S(v, "c_name"))
        let reply = Proto.buildReply(id: B(v, "s_id"), pub: s.pub, nonce: B(v, "s_nonce"), name: S(v, "s_name"))
        let reveal = Proto.buildReveal(pub: c.pub, nonce: B(v, "c_nonce"))
        let th = Proto.transcript(hello: hello, reply: reply, reveal: reveal)
        let zc = (try? c.agree(s.pub)) ?? []
        let zs = (try? s.agree(c.pub)) ?? []
        var code = ""
        var kPair = B(v, "k_pair_in")
        if mode == Proto.modePair {
            let p = Proto.derivePair(th: th, z: zc)
            code = p.code
            kPair = p.kPair
        }
        let keys = Proto.deriveSession(th: th, z: zc, kPair: kPair)
        let ok = c.pub == B(v, "c_pub") && s.pub == B(v, "s_pub") && commit == B(v, "commit")
            && hello == B(v, "hello") && reply == B(v, "reply") && reveal == B(v, "reveal")
            && th == B(v, "th") && zc == B(v, "z") && zs == zc && code == S(v, "code")
            && kPair == B(v, "k_pair") && keys.c2s == B(v, "k_c2s") && keys.s2c == B(v, "k_s2c")
        check(ok, "handshake #\(i) (mode \(mode))")
    }

    for (i, v) in (root["frames"] as? [[String: Any]] ?? []).enumerated() {
        let type = UInt8(N(v, "type"))
        let framed = (try? FrameCipher(key: B(v, "key"), counter: N(v, "counter")).seal(type: type, payload: B(v, "payload"))) ?? []
        let expected = B(v, "frame")
        let opened = (try? FrameCipher(key: B(v, "key"), counter: N(v, "counter")).open(Array(expected[4...]))) ?? []
        check(framed == expected && opened == [type] + B(v, "payload"), "frame #\(i)")
    }

    for (i, v) in (root["beacons"] as? [[String: Any]] ?? []).enumerated() {
        let bytes = Proto.buildBeacon(id: B(v, "id"), port: UInt16(N(v, "port")), flags: UInt8(N(v, "flags")), name: S(v, "name"))
        let parsed = Proto.parseBeacon(B(v, "bytes"))
        check(bytes == B(v, "bytes") && parsed?.port == UInt16(N(v, "port")) && parsed?.name == S(v, "name"), "beacon #\(i)")
    }
}

// ── 파싱 경계 ───────────────────────────────────────────────────────────
func parsing() {
    let id = [UInt8](repeating: 0, count: 16), commit = [UInt8](repeating: 0, count: 32)
    let pub = [UInt8](repeating: 0, count: 65), nonce = [UInt8](repeating: 0, count: 16)
    let hello = Proto.buildHello(mode: 1, id: id, commit: commit, name: "이름")
    check(Proto.parseHello(hello)?.name == "이름", "hello round trip")
    check(Proto.parseHello(Array(hello.dropLast())) == nil, "hello truncated → reject")
    check(Proto.parseHello(hello + [0]) == nil, "hello trailing byte → reject")
    check(Proto.parseReply(Proto.buildReply(id: id, pub: pub, nonce: nonce, name: "x"))?.name == "x", "reply round trip")
    check(Proto.parseReveal(Proto.buildReveal(pub: pub, nonce: nonce)) != nil, "reveal round trip")
    check(Proto.parseReveal([UInt8](repeating: 0, count: 81)) == nil, "reveal wrong length → reject")
    check(Proto.nameBytes(String(repeating: "가", count: 40)).count == 63, "name truncated at char boundary (63 bytes)")

    let key = Proto.randomBytes(32)
    var f = (try? FrameCipher(key: key).seal(type: Proto.mClip, payload: [1, 2, 3])) ?? []
    f[f.count - 1] ^= 1
    check((try? FrameCipher(key: key).open(Array(f[4...]))) == nil, "tampered frame → reject")
    let g = (try? FrameCipher(key: key).seal(type: Proto.mClip, payload: [1, 2, 3])) ?? []
    check((try? FrameCipher(key: key, counter: 1).open(Array(g[4...]))) == nil, "replayed/out-of-order frame → reject")
    check((try? Ecdh().agree([4] + [UInt8](repeating: 0, count: 64))) == nil, "public key not on curve → reject")
}

// ── 루프백 ──────────────────────────────────────────────────────────────
final class Peer {
    let dir: URL
    let store: Store
    let node: Node
    private let lock = NSLock()
    private var clips: [String] = []
    var token: AnyObject?
    var code: String?
    var pairResult: Bool?

    init(dir: URL? = nil) {
        self.dir = dir ?? FileManager.default.temporaryDirectory.appendingPathComponent("clipa-test-" + UUID().uuidString)
        store = Store(dir: self.dir)
        node = Node(store: store, tcpPort: 0, discovery: false)
        node.clipReceived = { [weak self] t in
            guard let me = self else { return }
            me.lock.lock(); me.clips.append(t); me.lock.unlock()
        }
        node.pairingPrompt = { [weak self] token, _, code in
            self?.token = token
            self?.code = code
        }
        node.pairingEnded = { [weak self] _, ok in self?.pairResult = ok }
        node.start()
    }

    var ep: Endpoint { Endpoint(ip: UInt32(0x7F00_0001).bigEndian, port: node.tcpPort) }
    var last: String? { lock.lock(); defer { lock.unlock() }; return clips.last }
    var count: Int { lock.lock(); defer { lock.unlock() }; return clips.count }
}

func loopback() {
    let a = Peer(), b = Peer()
    defer {
        for p in [a, b] { try? FileManager.default.removeItem(at: p.dir) }
    }

    b.node.enterPairingMode()
    b.node.dialPair(a.ep)
    usleep(500_000)
    check(a.code == nil && b.code == nil, "pairing refused when not in pairing mode")
    b.node.cancelPairingMode()

    a.node.enterPairingMode()
    b.node.enterPairingMode()
    b.node.dialPair(a.ep)
    _ = until { a.code != nil && b.code != nil }
    check(a.code != nil && a.code == b.code && a.code?.count == 6, "both sides show the same code (\(a.code ?? "-"))")
    guard let ta = a.token, let tb = b.token else { return }

    a.node.confirmPairing(ta, true)
    usleep(200_000)
    check(!a.node.paired && !b.node.paired, "nothing saved after only one side confirms")
    b.node.confirmPairing(tb, true)
    check(until { a.pairResult == true && b.pairResult == true }, "pairing completes after both confirm")
    check(a.node.connected && b.node.connected && a.node.paired && b.node.paired, "paired and connected")

    let text = "안녕 Clipa 😀\r\nline2"
    a.node.sendClip(text)
    check(until { b.last == text }, "clip A → B")
    b.node.sendClip("reply")
    check(until { a.last == "reply" }, "clip B → A")

    let big = String(repeating: "가", count: Proto.maxText / 3)
    a.node.sendClip(big)
    check(until(5000) { b.last == big }, "clip of \(big.utf8.count) bytes")

    for i in 0..<200 { a.node.sendClip("n\(i)") }
    check(until { b.last == "n199" }, "200 rapid clips arrive")

    // 재시작 후 저장된 키로 재연결
    b.node.stop()
    check(until { !a.node.connected }, "A notices B went away")
    let b2 = Peer(dir: b.dir)
    b2.node.dialSession(a.ep)
    check(until { a.node.connected && b2.node.connected }, "reconnect with stored key (no pairing)")
    b2.node.sendClip("after restart")
    check(until { a.last == "after restart" }, "clip after reconnect")

    // 동시 접속
    b2.node.kick()
    _ = until { !a.node.connected && !b2.node.connected }
    a.node.dialSession(b2.ep)
    b2.node.dialSession(a.ep)
    _ = until { a.node.connected && b2.node.connected }
    usleep(700_000)
    a.node.sendClip("sim1")
    b2.node.sendClip("sim2")
    check(until { b2.last == "sim1" && a.last == "sim2" } && a.node.connected && b2.node.connected,
          "simultaneous dial settles on one connection")

    // 페어링 안 된 기기는 세션을 못 연다
    let c = Peer()
    defer { try? FileManager.default.removeItem(at: c.dir) }
    c.node.dialSession(a.ep)
    usleep(500_000)
    check(!c.node.connected, "unpaired device cannot open a session")

    // 연결 해제
    a.node.unpair()
    check(until { !a.node.connected && !b2.node.connected } && !a.node.paired, "unpair drops the session")
}

// ── 상호 운용 테스트 서버 ───────────────────────────────────────────────
// Windows 의 `Clipa.Tests interop <맥 IP>` 가 접속해 온다. 임시 폴더를 쓰고, 확인 숫자는 자동으로 수락한다(테스트 전용).
func serve(port: UInt16, discover: Bool) -> Never {
    let dir = FileManager.default.temporaryDirectory.appendingPathComponent("clipa-interop-" + UUID().uuidString)
    let node = Node(store: Store(dir: dir), tcpPort: port, discovery: discover)
    node.pairingPrompt = { token, peer, code in
        print("pairing with '\(peer)', code \(code)")
        node.confirmPairing(token, true)
    }
    node.pairingEnded = { _, ok in print(ok ? "paired" : "pairing failed") }
    node.clipReceived = { text in
        if text == "quit" {
            print("quit")
            try? FileManager.default.removeItem(at: dir)
            exit(0)
        }
        print("clip \(text.utf8.count) bytes")
        node.sendClip("echo:" + text)
    }
    node.start()
    node.enterPairingMode()
    print("serving on port \(node.tcpPort) (pairing mode open for 2 minutes)")
    setvbuf(stdout, nil, _IONBF, 0)
    sleep(300)
    try? FileManager.default.removeItem(at: dir)
    print("timeout")
    exit(1)
}

if CommandLine.arguments.count > 1, CommandLine.arguments[1] == "serve" {
    setvbuf(stdout, nil, _IONBF, 0)
    serve(port: CommandLine.arguments.count > 2 ? UInt16(CommandLine.arguments[2]) ?? 41500 : 41500,
          discover: CommandLine.arguments.count > 3 && CommandLine.arguments[3] == "discover")
}

let vectors = CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : "../protocol/vectors.json"
print("[vectors]")
verifyVectors(vectors)
print("[parsing]")
parsing()
print("[loopback]")
loopback()
print(failures == 0 ? "\nALL PASSED" : "\n\(failures) FAILED")
exit(failures == 0 ? 0 : 1)
