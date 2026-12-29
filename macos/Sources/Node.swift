// 네트워크 코어 — DESIGN.md 5~6장. 탐색(UDP), 세션(TCP), 페어링.
// windows/Clipa/Core/Node.cs 와 같은 구조·같은 규칙이다. 한쪽을 고치면 다른 쪽도 고친다.
// UI·클립보드를 모른다. 콜백은 백그라운드 스레드에서 불리므로 받는 쪽이 메인 스레드로 넘겨야 한다.
import Darwin
import Foundation

struct Endpoint {
    var ip: UInt32          // 네트워크 바이트 순서 (in_addr.s_addr 그대로)
    var port: UInt16        // 호스트 바이트 순서

    var ipText: String {
        var a = in_addr(s_addr: ip)
        var buf = [CChar](repeating: 0, count: Int(INET_ADDRSTRLEN))
        inet_ntop(AF_INET, &a, &buf, socklen_t(INET_ADDRSTRLEN))
        return String(cString: buf)
    }

    var sin: sockaddr_in {
        var a = sockaddr_in()
        a.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        a.sin_family = sa_family_t(AF_INET)
        a.sin_port = port.bigEndian
        a.sin_addr.s_addr = ip
        return a
    }
}

/// BSD 소켓을 Swift 에서 쓰기 위한 얇은 래퍼.
enum Sock {
    private static let addrLen = socklen_t(MemoryLayout<sockaddr_in>.size)

    static func setOpt(_ fd: Int32, _ level: Int32, _ name: Int32, _ value: Int32) {
        var v = value
        setsockopt(fd, level, name, &v, socklen_t(MemoryLayout<Int32>.size))
    }

    static func tune(_ fd: Int32) {
        setOpt(fd, IPPROTO_TCP, TCP_NODELAY, 1)
        setOpt(fd, SOL_SOCKET, SO_NOSIGPIPE, 1)      // 끊긴 소켓에 써도 프로세스가 죽지 않게
    }

    static func bind(_ fd: Int32, port: UInt16) -> Bool {
        var a = Endpoint(ip: 0, port: port).sin
        return withUnsafePointer(to: &a) {
            $0.withMemoryRebound(to: Darwin.sockaddr.self, capacity: 1) { Darwin.bind(fd, $0, addrLen) }
        } == 0
    }

    static func localPort(_ fd: Int32) -> UInt16 {
        var a = sockaddr_in()
        var len = addrLen
        _ = withUnsafeMutablePointer(to: &a) {
            $0.withMemoryRebound(to: Darwin.sockaddr.self, capacity: 1) { getsockname(fd, $0, &len) }
        }
        return UInt16(bigEndian: a.sin_port)
    }

    static func accept(_ fd: Int32) -> (fd: Int32, from: Endpoint)? {
        var a = sockaddr_in()
        var len = addrLen
        let c = withUnsafeMutablePointer(to: &a) {
            $0.withMemoryRebound(to: Darwin.sockaddr.self, capacity: 1) { Darwin.accept(fd, $0, &len) }
        }
        if c < 0 { return nil }
        return (c, Endpoint(ip: a.sin_addr.s_addr, port: UInt16(bigEndian: a.sin_port)))
    }

    /// 제한 시간 안에 연결한다. 성공하면 소켓은 다시 블로킹 모드다.
    static func connect(_ fd: Int32, _ ep: Endpoint, timeoutMs: Int32) -> Bool {
        let flags = fcntl(fd, F_GETFL, 0)
        _ = fcntl(fd, F_SETFL, flags | O_NONBLOCK)
        var a = ep.sin
        let r = withUnsafePointer(to: &a) {
            $0.withMemoryRebound(to: Darwin.sockaddr.self, capacity: 1) { Darwin.connect(fd, $0, addrLen) }
        }
        if r != 0 {
            if errno != EINPROGRESS { return false }
            var p = pollfd(fd: fd, events: Int16(POLLOUT), revents: 0)
            if poll(&p, 1, timeoutMs) != 1 { return false }
            var err: Int32 = 0
            var len = socklen_t(MemoryLayout<Int32>.size)
            if getsockopt(fd, SOL_SOCKET, SO_ERROR, &err, &len) != 0 || err != 0 { return false }
        }
        _ = fcntl(fd, F_SETFL, flags)
        return true
    }

    /// 0 이면 제한 없음.
    static func setRecvTimeout(_ fd: Int32, ms: Int) {
        var tv = timeval(tv_sec: ms / 1000, tv_usec: Int32(ms % 1000 * 1000))
        setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &tv, socklen_t(MemoryLayout<timeval>.size))
    }

    static func sendAll(_ fd: Int32, _ data: [UInt8]) -> Bool {
        var off = 0
        while off < data.count {
            let n = data.withUnsafeBytes { Darwin.send(fd, $0.baseAddress! + off, data.count - off, 0) }
            if n < 0 && errno == EINTR { continue }
            if n <= 0 { return false }
            off += n
        }
        return true
    }

    static func readExact(_ fd: Int32, _ count: Int) -> [UInt8]? {
        var buf = [UInt8](repeating: 0, count: count)
        var off = 0
        while off < count {
            let n = buf.withUnsafeMutableBytes { Darwin.recv(fd, $0.baseAddress! + off, count - off, 0) }
            if n < 0 && errno == EINTR { continue }
            if n <= 0 { return nil }
            off += n
        }
        return buf
    }

    /// 프레임 본문(길이 프리픽스 제외)을 읽는다.
    static func readFrame(_ fd: Int32) -> [UInt8]? {
        guard let h = readExact(fd, 4) else { return nil }
        let len = Int(h[0]) << 24 | Int(h[1]) << 16 | Int(h[2]) << 8 | Int(h[3])
        guard len > 0, len <= Proto.maxFrame else { return nil }
        return readExact(fd, len)
    }

    static func sendTo(_ fd: Int32, _ data: [UInt8], _ ep: Endpoint) {
        var a = ep.sin
        _ = data.withUnsafeBytes { d in
            withUnsafePointer(to: &a) {
                $0.withMemoryRebound(to: Darwin.sockaddr.self, capacity: 1) { sendto(fd, d.baseAddress, d.count, 0, $0, addrLen) }
            }
        }
    }

    static func recvFrom(_ fd: Int32) -> (data: [UInt8], from: Endpoint)? {
        var buf = [UInt8](repeating: 0, count: 512)
        var a = sockaddr_in()
        var len = addrLen
        let n = buf.withUnsafeMutableBytes { b in
            withUnsafeMutablePointer(to: &a) {
                $0.withMemoryRebound(to: Darwin.sockaddr.self, capacity: 1) { recvfrom(fd, b.baseAddress, 512, 0, $0, &len) }
            }
        }
        if n < 0 { return nil }
        return (Array(buf[0..<n]), Endpoint(ip: a.sin_addr.s_addr, port: UInt16(bigEndian: a.sin_port)))
    }

    /// 255.255.255.255 와, 활성 인터페이스마다 그 서브넷의 브로드캐스트 주소.
    static func broadcastTargets() -> [UInt32] {
        var list: [UInt32] = [0xFFFF_FFFF]
        var head: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&head) == 0 else { return list }
        defer { freeifaddrs(head) }
        var cur = head
        while let i = cur {
            let flags = Int32(i.pointee.ifa_flags)
            if flags & IFF_UP != 0, flags & IFF_BROADCAST != 0, flags & IFF_LOOPBACK == 0,
               let addr = i.pointee.ifa_addr, addr.pointee.sa_family == sa_family_t(AF_INET),
               let bc = i.pointee.ifa_dstaddr {            // 브로드캐스트 인터페이스에서는 이 필드가 브로드캐스트 주소다
                let b = bc.withMemoryRebound(to: sockaddr_in.self, capacity: 1) { $0.pointee.sin_addr.s_addr }
                if b != 0, !list.contains(b) { list.append(b) }
            }
            cur = i.pointee.ifa_next
        }
        return list
    }

    /// "1.2.3.4", "1.2.3.4:5000", "host", "host:5000"
    static func resolve(_ text: String) -> Endpoint? {
        var host = text
        var port = Proto.port
        if let colon = text.lastIndex(of: ":"), let p = UInt16(text[text.index(after: colon)...]) {
            port = p
            host = String(text[..<colon])
        }
        var a = in_addr()
        if inet_pton(AF_INET, host, &a) == 1 { return Endpoint(ip: a.s_addr, port: port) }

        var hints = addrinfo()
        hints.ai_family = AF_INET
        hints.ai_socktype = SOCK_STREAM
        var res: UnsafeMutablePointer<addrinfo>?
        guard getaddrinfo(host, nil, &hints, &res) == 0, let first = res else { return nil }
        defer { freeaddrinfo(res) }
        guard let sa = first.pointee.ai_addr else { return nil }
        let ip = sa.withMemoryRebound(to: sockaddr_in.self, capacity: 1) { $0.pointee.sin_addr.s_addr }
        return Endpoint(ip: ip, port: port)
    }
}

final class Conn {
    let fd: Int32
    let dialed: Bool            // 내가 건 연결인가
    let remote: Endpoint
    var peerId: [UInt8] = []
    var peerName = ""
    var pairing = false, localOk = false, remoteOk = false, authenticated = false
    var kPair: [UInt8]?
    var code = ""
    var tx: FrameCipher!
    var rx: FrameCipher!
    var created: UInt64 = 0, lastRx: UInt64 = 0, lastTx: UInt64 = 0
    private let sendLock = NSLock()
    private let stateLock = NSLock()
    private var released = false

    init(fd: Int32, dialed: Bool, remote: Endpoint) {
        self.fd = fd
        self.dialed = dialed
        self.remote = remote
    }

    func send(_ type: UInt8, _ payload: [UInt8]) -> Bool {
        sendLock.lock(); defer { sendLock.unlock() }
        stateLock.lock()
        let gone = released
        stateLock.unlock()
        if gone { return false }
        // 암호화와 전송을 같은 잠금 안에서 해야 카운터 순서가 지켜진다.
        guard let f = try? tx.seal(type: type, payload: payload), Sock.sendAll(fd, f) else { return false }
        lastTx = Node.now
        return true
    }

    /// 읽기·쓰기 중인 스레드를 깨워 연결을 끝낸다. 여러 번, 아무 스레드에서나 불러도 된다.
    /// fd 를 실제로 닫는 것은 release() 이고, 그 뒤에는 아무것도 하지 않는다
    /// (닫힌 fd 번호는 OS가 새 연결에 다시 쓰므로, 뒤늦은 shutdown 이 남의 연결을 끊으면 안 된다).
    func close() {
        stateLock.lock()
        if !released { shutdown(fd, SHUT_RDWR) }
        stateLock.unlock()
    }

    /// fd 를 닫는다. 이 연결을 소유한 스레드가 끝날 때 한 번 부른다.
    func release() {
        close()                 // 보내는 중인 스레드가 있으면 깨운다
        sendLock.lock()         // 그 전송이 끝나기를 기다린다
        stateLock.lock()
        if !released {
            released = true
            Darwin.close(fd)
        }
        stateLock.unlock()
        sendLock.unlock()
    }
}

final class Node {
    private static let beaconMs: UInt64 = 3000, pingMs: UInt64 = 10000, deadMs: UInt64 = 25000
    private static let handshakeMs = 5000
    private static let pairingModeMs: UInt64 = 120_000, pairConfirmMs: UInt64 = 60000, simultaneousMs: UInt64 = 5000
    private static let pairGraceMs = 1500

    /// 상대가 보낸 클립보드 텍스트.
    var clipReceived: ((String) -> Void)?
    /// 연결·페어링 상태가 바뀜 (아이콘·메뉴 갱신용).
    var stateChanged: (() -> Void)?
    /// (토큰, 상대 이름, 6자리 숫자) 확인 대화상자를 띄울 것. 결과는 confirmPairing(토큰, ok).
    var pairingPrompt: ((AnyObject, String, String) -> Void)?
    /// (토큰, 성공 여부) 페어링 시도가 끝남.
    var pairingEnded: ((AnyObject, Bool) -> Void)?
    /// 페어링 모드가 상대를 못 찾고 시간 초과로 닫힘.
    var pairingModeExpired: (() -> Void)?

    private let store: Store
    private let udpPort: UInt16
    private let discovery: Bool
    private(set) var tcpPort: UInt16
    private let gate = NSLock()
    private let sendQ = DispatchQueue(label: "clipa.send")
    private var rejected = Set<String>()
    private var udp: Int32 = -1, listener: Int32 = -1
    private var session: Conn?, pairConn: Conn?
    private var dialing = false, pairDialing = false, pairDialAbandoned = false, pairDialScheduled = false, stopped = false
    private var pairingUntil: UInt64 = 0, pairDeadline: UInt64 = 0, lastBeacon: UInt64 = 0, nextDirect: UInt64 = 0
    private var directBackoff: UInt64 = 3000, directIndex = 0
    private var timer: DispatchSourceTimer?

    /// 밀리초 단위 단조 시계.
    static var now: UInt64 { DispatchTime.now().uptimeNanoseconds / 1_000_000 }

    private static func less(_ a: [UInt8], _ b: [UInt8]) -> Bool { a.lexicographicallyPrecedes(b) }

    private func locked<T>(_ body: () -> T) -> T {
        gate.lock(); defer { gate.unlock() }
        return body()
    }

    init(store: Store, tcpPort: UInt16 = Proto.port, udpPort: UInt16 = Proto.port, discovery: Bool = true) {
        self.store = store
        self.tcpPort = tcpPort
        self.udpPort = udpPort
        self.discovery = discovery
    }

    var connected: Bool { locked { session != nil } }
    var paired: Bool { store.peerId != nil }
    var peerName: String? { store.peerName }
    var pairingMode: Bool { locked { pairingUntil != 0 } }

    // ── 시작 / 종료 ─────────────────────────────────────────────────────
    func start() {
        signal(SIGPIPE, SIG_IGN)

        listener = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP)
        Sock.setOpt(listener, SOL_SOCKET, SO_REUSEADDR, 1)
        if !Sock.bind(listener, port: tcpPort) {
            // 포트가 사용 중이면 임의 포트. 실제 포트는 비콘에 실린다.
            _ = Sock.bind(listener, port: 0)
        }
        tcpPort = Sock.localPort(listener)
        listen(listener, 4)
        Thread.detachNewThread { [self] in acceptLoop() }

        if discovery {
            let u = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP)
            Sock.setOpt(u, SOL_SOCKET, SO_REUSEADDR, 1)
            Sock.setOpt(u, SOL_SOCKET, SO_REUSEPORT, 1)
            Sock.setOpt(u, SOL_SOCKET, SO_BROADCAST, 1)
            if Sock.bind(u, port: udpPort) {
                udp = u
                Thread.detachNewThread { [self] in udpLoop(u) }
            } else {
                Darwin.close(u)     // 탐색 없이도 마지막 IP·peer_host 로 연결은 된다
            }
        }

        let t = DispatchSource.makeTimerSource(queue: DispatchQueue.global(qos: .utility))
        t.schedule(deadline: .now() + 1, repeating: 1.0, leeway: .milliseconds(100))
        t.setEventHandler { [weak self] in self?.tick() }
        t.resume()
        timer = t
    }

    func stop() {
        let (s, p): (Conn?, Conn?) = locked {
            stopped = true
            return (session, pairConn)
        }
        timer?.cancel()
        s?.close()
        p?.close()
        if listener >= 0 { shutdown(listener, SHUT_RDWR); Darwin.close(listener) }
        if udp >= 0 { Darwin.close(udp) }
    }

    // ── 바깥에서 부르는 동작 ────────────────────────────────────────────
    func sendClip(_ text: String) {
        guard let c = locked({ session }) else { return }
        safeSend(c, Proto.mClip, Array(text.utf8))
    }

    func enterPairingMode() {
        locked {
            pairingUntil = Node.now + Node.pairingModeMs
            rejected.removeAll()
            lastBeacon = 0
        }
        sendBeacon()
        stateChanged?()
    }

    func cancelPairingMode() {
        let p: Conn? = locked {
            pairingUntil = 0
            return pairConn
        }
        p?.close()
        stateChanged?()
    }

    func confirmPairing(_ token: AnyObject, _ ok: Bool) {
        let c: Conn? = locked {
            guard let c = pairConn, c === token else { return nil }     // 이미 끝난 시도
            if ok { c.localOk = true } else { rejected.insert(Proto.hex(c.peerId)) }
            return c
        }
        guard let conn = c else { return }
        if !ok { conn.close(); return }
        sendQ.async { [self] in
            if !conn.send(Proto.mConfirm, []) { conn.close(); return }
            tryCompletePairing(conn)
        }
    }

    func unpair() {
        let s: Conn? = locked {
            let s = session
            session = nil
            return s
        }
        store.clearPairing()
        s?.close()
        stateChanged?()
    }

    /// 절전에서 깨어났을 때: 죽었을 연결을 버리고 바로 다시 찾는다.
    func kick() {
        let s: Conn? = locked {
            nextDirect = 0
            directBackoff = 3000
            lastBeacon = 0
            return session
        }
        s?.close()
    }

    // ── TCP 수신 ────────────────────────────────────────────────────────
    private func acceptLoop() {
        while !stopped {
            guard let (fd, from) = Sock.accept(listener) else {
                if stopped { return }
                usleep(200_000)
                continue
            }
            Sock.tune(fd)
            let conn = Conn(fd: fd, dialed: false, remote: from)
            Thread.detachNewThread { [self] in
                Sock.setRecvTimeout(fd, ms: Node.handshakeMs)
                if serverHandshake(conn) {
                    Sock.setRecvTimeout(fd, ms: 0)
                    afterHandshake(conn)        // 연결이 끝날 때까지 돌아오지 않는다
                }
                conn.release()
            }
        }
    }

    private func serverHandshake(_ conn: Conn) -> Bool {
        guard let hello = Sock.readFrame(conn.fd), let h = Proto.parseHello(hello),
              h.version == Proto.version, h.id != store.id else { return false }

        let pairing = h.mode == Proto.modePair
        let allowed: Bool = locked {
            if pairing {
                if pairingUntil == 0 || pairConn != nil || rejected.contains(Proto.hex(h.id)) { return false }
                // 내가 걸고 있는데 상대의 연결이 먼저 도착했다 = 내 쪽에서는 상대에게 닿지 못하고 있다
                // (예: 상대의 방화벽이 수신을 막음). 받은 연결을 쓰고 내가 걸던 것은 버린다.
                if pairDialing { pairDialAbandoned = true }
                return true
            }
            guard h.mode == Proto.modeSession, let peer = store.peerId else { return false }
            return h.id == peer
        }
        guard allowed else { return false }
        var kPair: [UInt8]? = nil
        if !pairing {
            kPair = store.loadPairKey()
            if kPair == nil { return false }
        }

        let ecdh = Ecdh()
        let nonce = Proto.randomBytes(Proto.nonceLen)
        let reply = Proto.buildReply(id: store.id, pub: ecdh.pub, nonce: nonce, name: store.name)
        guard Sock.sendAll(conn.fd, Proto.frame(reply)) else { return false }

        guard let reveal = Sock.readFrame(conn.fd), let r = Proto.parseReveal(reveal),
              Proto.commit(pub: r.pub, nonce: r.nonce) == h.commit,
              let z = try? ecdh.agree(r.pub) else { return false }

        let th = Proto.transcript(hello: hello, reply: reply, reveal: reveal)
        if pairing {
            let p = Proto.derivePair(th: th, z: z)
            conn.code = p.code
            conn.kPair = p.kPair
            conn.pairing = true
            kPair = p.kPair
        }
        let keys = Proto.deriveSession(th: th, z: z, kPair: kPair!)
        conn.tx = FrameCipher(key: keys.s2c)
        conn.rx = FrameCipher(key: keys.c2s)
        conn.peerId = h.id
        conn.peerName = h.name
        return true
    }

    // ── TCP 발신 ────────────────────────────────────────────────────────
    private func clientHandshake(_ conn: Conn, pairing: Bool) -> Bool {
        var kPair: [UInt8]? = nil
        var expect: [UInt8]? = nil
        if !pairing {
            expect = store.peerId
            kPair = store.loadPairKey()
            if expect == nil || kPair == nil { return false }
        }

        let ecdh = Ecdh()
        let nonce = Proto.randomBytes(Proto.nonceLen)
        let hello = Proto.buildHello(mode: pairing ? Proto.modePair : Proto.modeSession, id: store.id,
                                     commit: Proto.commit(pub: ecdh.pub, nonce: nonce), name: store.name)
        guard Sock.sendAll(conn.fd, Proto.frame(hello)) else { return false }

        guard let reply = Sock.readFrame(conn.fd), let r = Proto.parseReply(reply),
              r.version == Proto.version, r.id != store.id else { return false }
        if let e = expect, r.id != e { return false }

        let reveal = Proto.buildReveal(pub: ecdh.pub, nonce: nonce)
        guard Sock.sendAll(conn.fd, Proto.frame(reveal)), let z = try? ecdh.agree(r.pub) else { return false }

        let th = Proto.transcript(hello: hello, reply: reply, reveal: reveal)
        if pairing {
            let p = Proto.derivePair(th: th, z: z)
            conn.code = p.code
            conn.kPair = p.kPair
            conn.pairing = true
            kPair = p.kPair
        }
        let keys = Proto.deriveSession(th: th, z: z, kPair: kPair!)
        conn.tx = FrameCipher(key: keys.c2s)
        conn.rx = FrameCipher(key: keys.s2c)
        conn.peerId = r.id
        conn.peerName = r.name
        return true
    }

    /// 연결하고 핸드셰이크까지 마친다. 호출한 스레드를 막는다.
    private func dial(_ ep: Endpoint, pairing: Bool) -> Conn? {
        let fd = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP)
        if fd < 0 { return nil }
        Sock.tune(fd)
        let conn = Conn(fd: fd, dialed: true, remote: ep)
        Sock.setRecvTimeout(fd, ms: Node.handshakeMs)
        guard Sock.connect(fd, ep, timeoutMs: Int32(Node.handshakeMs)), clientHandshake(conn, pairing: pairing) else {
            conn.release()
            return nil
        }
        Sock.setRecvTimeout(fd, ms: 0)
        return conn
    }

    /// 새 스레드에서 세션 연결을 시도한다. 연결되면 그 스레드가 읽기 루프가 된다.
    func dialSession(_ ep: Endpoint) {
        let go: Bool = locked {
            if dialing || stopped || store.peerId == nil { return false }
            dialing = true
            return true
        }
        guard go else { return }
        Thread.detachNewThread { [self] in
            let conn = dial(ep, pairing: false)
            locked { dialing = false }
            if let c = conn {
                afterHandshake(c)
                c.release()
            }
        }
    }

    func dialPair(_ ep: Endpoint) {
        let go: Bool = locked {
            if pairingUntil == 0 || pairConn != nil || pairDialing || stopped { return false }
            pairDialing = true
            pairDialAbandoned = false
            return true
        }
        guard go else { return }
        Thread.detachNewThread { [self] in
            let conn = dial(ep, pairing: true)
            locked { pairDialing = false }
            if let c = conn {
                afterHandshake(c)
                c.release()
            }
        }
    }

    // ── 연결 수명 ───────────────────────────────────────────────────────
    private func afterHandshake(_ conn: Conn) {
        let t = Node.now
        conn.created = t
        conn.lastRx = t
        conn.lastTx = t
        if conn.pairing {
            let ok: Bool = locked {
                let free = pairingUntil != 0 && pairConn == nil && !(conn.dialed && pairDialAbandoned)
                    && !rejected.contains(Proto.hex(conn.peerId))
                if free {
                    pairConn = conn
                    pairDeadline = Node.now + Node.pairConfirmMs
                }
                return free
            }
            if !ok { return }
            pairingPrompt?(conn, conn.peerName, conn.code)
        } else {
            // 첫 암호화 프레임이 서로에게 페어 키를 가졌다는 증명이 된다.
            safeSend(conn, Proto.mPing, [])
            DispatchQueue.global().asyncAfter(deadline: .now() + .milliseconds(Node.handshakeMs)) {
                if !conn.authenticated { conn.close() }
            }
        }
        readLoop(conn)
        onClosed(conn)
    }

    private func readLoop(_ conn: Conn) {
        while true {
            guard let body = Sock.readFrame(conn.fd), let pt = try? conn.rx.open(body) else { return }   // 실패하면 연결 종료
            conn.lastRx = Node.now

            if !conn.authenticated && !conn.pairing {
                conn.authenticated = true
                if !adopt(conn) { return }
            }

            switch pt[0] {
            case Proto.mPing:
                safeSend(conn, Proto.mPong, [])
            case Proto.mConfirm:
                if conn.pairing {
                    conn.remoteOk = true
                    tryCompletePairing(conn)
                }
            case Proto.mClip:
                if locked({ session === conn }) { clipReceived?(String(decoding: pt[1...], as: UTF8.self)) }
            default:
                break
            }
        }
    }

    /// 보내기는 전용 큐에서 한다 (메인 스레드를 막지 않고, 순서는 지킨다).
    private func safeSend(_ c: Conn, _ type: UInt8, _ payload: [UInt8]) {
        sendQ.async {
            if !c.send(type, payload) { c.close() }
        }
    }

    /// 인증된 연결을 현재 세션으로 삼는다. 동시 접속에서 진 연결이면 닫고 false.
    @discardableResult
    private func adopt(_ conn: Conn, force: Bool = false) -> Bool {
        let drop: Conn? = locked {
            var loser: Conn? = nil
            if let old = session, old !== conn {
                let t = Node.now
                if !force && old.dialed != conn.dialed && t - min(t, old.created) < Node.simultaneousMs {
                    // 동시 접속: ID가 작은 쪽이 건 연결만 남긴다. 양쪽이 같은 결론을 낸다.
                    let iAmSmaller = Node.less(store.id, conn.peerId)
                    loser = old.dialed == iAmSmaller ? conn : old
                } else {
                    loser = old     // 그 외에는 새 연결이 죽은 연결을 대체한다.
                }
            }
            if loser !== conn {
                conn.created = Node.now
                session = conn
                directBackoff = 3000
            }
            return loser
        }
        drop?.close()
        if drop === conn { return false }

        // 내가 건 연결이면 상대의 수신 포트를 안다. 받은 연결이면 기본 포트로 가정한다.
        let port = conn.dialed ? conn.remote.port : Proto.port
        store.setLastHost("\(conn.remote.ipText):\(port)")
        stateChanged?()
        return true
    }

    private func tryCompletePairing(_ conn: Conn) {
        let done: Bool = locked {
            guard pairConn === conn, conn.localOk, conn.remoteOk, let key = conn.kPair else { return false }
            let port = conn.dialed ? conn.remote.port : Proto.port
            store.savePairing(peerId: conn.peerId, peerName: conn.peerName, key: key, host: "\(conn.remote.ipText):\(port)")
            pairConn = nil
            pairingUntil = 0
            rejected.removeAll()
            conn.pairing = false
            conn.authenticated = true
            return true
        }
        guard done else { return }
        adopt(conn, force: true)
        pairingEnded?(conn, true)
    }

    private func onClosed(_ conn: Conn) {
        let (wasSession, wasPair, quiet): (Bool, Bool, Bool) = locked {
            var s = false, p = false
            if session === conn {
                session = nil
                s = true
                nextDirect = Node.now + 300
                directBackoff = 3000
                lastBeacon = 0
            }
            if pairConn === conn {
                pairConn = nil
                p = true
            }
            return (s, p, stopped)
        }
        if quiet { return }
        if wasPair { pairingEnded?(conn, false) }
        if wasSession || wasPair { stateChanged?() }
    }

    // ── 탐색 ────────────────────────────────────────────────────────────
    private func udpLoop(_ u: Int32) {
        while !stopped {
            guard let (data, from) = Sock.recvFrom(u) else {
                if stopped { return }
                usleep(100_000)
                continue
            }
            if let b = Proto.parseBeacon(data) { onBeacon(b, from) }
        }
    }

    private func onBeacon(_ b: Beacon, _ from: Endpoint) {
        if b.id == store.id { return }
        let pairFlag = b.flags & Proto.flagPairing != 0
        let (interesting, dialS, dialP): (Bool, Bool, Bool) = locked {
            var care = false, sess = false, pair = false
            if let peer = store.peerId, b.id == peer {
                care = true
                // 상대가 비콘을 보낸다 = 상대는 끊겼다고 본다. 내 연결이 살아 있어 보여도 죽은 것이다.
                if let s = session {
                    let t = Node.now
                    if !pairFlag && t - min(t, s.created) > Node.simultaneousMs { sess = true }
                } else {
                    sess = true
                }
            }
            if pairingUntil != 0 && pairFlag && !rejected.contains(Proto.hex(b.id)) {
                care = true
                if pairConn == nil && !pairDialing { pair = true }
            }
            return (care, sess, pair)
        }
        if !interesting { return }

        // 브로드캐스트가 한 방향만 통하는 네트워크 대비: 유니캐스트로 한 번 응답한다.
        if b.flags & Proto.flagReply == 0 { sendBeacon(replyTo: from) }

        let ep = Endpoint(ip: from.ip, port: b.port)
        if dialP {
            // 동시에 걸지 않도록 ID가 작은 쪽이 바로 건다. 큰 쪽은 잠깐 기다렸다가,
            // 그때까지 연결이 안 왔으면(작은 쪽이 나에게 닿지 못하는 경우) 직접 건다.
            if Node.less(store.id, b.id) {
                dialPair(ep)
            } else {
                let go: Bool = locked {
                    if pairDialScheduled { return false }
                    pairDialScheduled = true
                    return true
                }
                if go {
                    DispatchQueue.global().asyncAfter(deadline: .now() + .milliseconds(Node.pairGraceMs)) { [self] in
                        locked { pairDialScheduled = false }
                        dialPair(ep)
                    }
                }
            }
        } else if dialS {
            dialSession(ep)
        }
    }

    private func sendBeacon(replyTo: Endpoint? = nil) {
        let u = udp
        if u < 0 { return }
        var flags: UInt8 = locked { pairingUntil != 0 ? Proto.flagPairing : 0 }
        if replyTo != nil { flags |= Proto.flagReply }
        let data = Proto.buildBeacon(id: store.id, port: tcpPort, flags: flags, name: store.name)

        if let to = replyTo {
            Sock.sendTo(u, data, to)
            return
        }
        for ip in Sock.broadcastTargets() { Sock.sendTo(u, data, Endpoint(ip: ip, port: udpPort)) }
    }

    // ── 주기 작업 (1초) ─────────────────────────────────────────────────
    private func tick() {
        let now = Node.now
        var dead: Conn?, ping: Conn?, stalePair: Conn?
        var beacon = false, expired = false
        var direct: String?
        locked {
            if pairingUntil != 0 && now > pairingUntil && pairConn == nil {
                pairingUntil = 0
                rejected.removeAll()
                expired = true
            }
            if let p = pairConn, now > pairDeadline { stalePair = p }

            let s = session
            if let s = s {
                if now - min(now, s.lastRx) > Node.deadMs { dead = s }
                else if now - min(now, s.lastTx) > Node.pingMs { ping = s }
            }

            let paired = store.peerId != nil
            if ((paired && s == nil) || pairingUntil != 0) && now - min(now, lastBeacon) >= Node.beaconMs {
                beacon = true
                lastBeacon = now
            }
            if paired && s == nil && !dialing && now >= nextDirect {
                // peer_host(직접 적은 주소)와 last_host(마지막으로 연결됐던 주소)를 번갈아 시도한다.
                let hosts = [store.peerHost, store.lastHost]
                direct = hosts[directIndex & 1] ?? hosts[(directIndex + 1) & 1]
                directIndex += 1
                nextDirect = now + directBackoff
                directBackoff = min(directBackoff * 2, 30000)
            }
        }
        dead?.close()
        stalePair?.close()
        if let p = ping { safeSend(p, Proto.mPing, []) }
        if beacon { sendBeacon() }
        if let h = direct {
            DispatchQueue.global().async { [self] in
                if let ep = Sock.resolve(h) { dialSession(ep) }
            }
        }
        if expired {
            pairingModeExpired?()
            stateChanged?()
        }
    }
}
