// Clipa 프로토콜 v1 — DESIGN.md 5장. 순수 함수만 둔다 (소켓·UI 없음).
// Windows 구현(windows/Clipa/Core/Protocol.cs)과 바이트 단위로 같아야 하며,
// protocol/vectors.json 이 그 기준이다.
import CryptoKit
import Foundation

struct Beacon {
    var id: [UInt8]
    var port: UInt16
    var flags: UInt8
    var name: String
}

struct HelloMsg {
    var version: UInt8
    var mode: UInt8
    var id: [UInt8]
    var commit: [UInt8]
    var name: String
}

struct ReplyMsg {
    var version: UInt8
    var id: [UInt8]
    var pub: [UInt8]
    var nonce: [UInt8]
    var name: String
}

struct RevealMsg {
    var pub: [UInt8]
    var nonce: [UInt8]
}

struct ProtoError: Error {}

enum Proto {
    static let port: UInt16 = 41414
    static let version: UInt8 = 1
    static let maxText = 1 << 20            // UTF-8 1 MiB
    static let maxFrame = maxText + 64

    static let tHello: UInt8 = 0x01, tReply: UInt8 = 0x02, tReveal: UInt8 = 0x03
    static let mConfirm: UInt8 = 0x10, mClip: UInt8 = 0x11, mPing: UInt8 = 0x12, mPong: UInt8 = 0x13

    static let flagPairing: UInt8 = 1, flagReply: UInt8 = 2
    static let modeSession: UInt8 = 0, modePair: UInt8 = 1

    static let idLen = 16, nonceLen = 16, pubLen = 65, hashLen = 32, keyLen = 32, tagLen = 16
    private static let maxName = 63
    private static let magic = Array("CLIPA1".utf8)

    // ── 이름 ────────────────────────────────────────────────────────────
    static func nameBytes(_ name: String) -> [UInt8] {
        let b = Array(name.utf8)
        if b.count <= maxName { return b }
        var n = maxName
        while n > 0 && (b[n] & 0xC0) == 0x80 { n -= 1 }     // 문자 중간에서 자르지 않는다
        return Array(b[0..<n])
    }

    private static func text(_ b: ArraySlice<UInt8>) -> String { String(decoding: b, as: UTF8.self) }

    // ── 비콘 ────────────────────────────────────────────────────────────
    static func buildBeacon(id: [UInt8], port: UInt16, flags: UInt8, name: String) -> [UInt8] {
        let nb = nameBytes(name)
        var d = magic
        d += id
        d += [UInt8(port >> 8), UInt8(port & 0xFF), flags, UInt8(nb.count)]
        d += nb
        return d
    }

    static func parseBeacon(_ d: [UInt8]) -> Beacon? {
        guard d.count >= 26, Array(d[0..<6]) == magic else { return nil }
        let nl = Int(d[25])
        guard nl <= maxName, d.count == 26 + nl else { return nil }
        return Beacon(id: Array(d[6..<22]), port: UInt16(d[22]) << 8 | UInt16(d[23]), flags: d[24], name: text(d[26...]))
    }

    // ── 핸드셰이크 메시지 ───────────────────────────────────────────────
    static func sha256(_ d: [UInt8]) -> [UInt8] { Array(SHA256.hash(data: d)) }

    static func commit(pub: [UInt8], nonce: [UInt8]) -> [UInt8] { sha256(pub + nonce) }

    static func buildHello(mode: UInt8, id: [UInt8], commit: [UInt8], name: String) -> [UInt8] {
        let nb = nameBytes(name)
        var d: [UInt8] = [tHello, version, mode]
        d += id
        d += commit
        d.append(UInt8(nb.count))
        d += nb
        return d
    }

    static func parseHello(_ d: [UInt8]) -> HelloMsg? {
        guard d.count >= 52, d[0] == tHello else { return nil }
        let nl = Int(d[51])
        guard nl <= maxName, d.count == 52 + nl else { return nil }
        return HelloMsg(version: d[1], mode: d[2], id: Array(d[3..<19]), commit: Array(d[19..<51]), name: text(d[52...]))
    }

    static func buildReply(id: [UInt8], pub: [UInt8], nonce: [UInt8], name: String) -> [UInt8] {
        let nb = nameBytes(name)
        var d: [UInt8] = [tReply, version]
        d += id
        d += pub
        d += nonce
        d.append(UInt8(nb.count))
        d += nb
        return d
    }

    static func parseReply(_ d: [UInt8]) -> ReplyMsg? {
        guard d.count >= 100, d[0] == tReply else { return nil }
        let nl = Int(d[99])
        guard nl <= maxName, d.count == 100 + nl else { return nil }
        return ReplyMsg(version: d[1], id: Array(d[2..<18]), pub: Array(d[18..<83]), nonce: Array(d[83..<99]), name: text(d[100...]))
    }

    static func buildReveal(pub: [UInt8], nonce: [UInt8]) -> [UInt8] { [tReveal] + pub + nonce }

    static func parseReveal(_ d: [UInt8]) -> RevealMsg? {
        guard d.count == 82, d[0] == tReveal else { return nil }
        return RevealMsg(pub: Array(d[1..<66]), nonce: Array(d[66..<82]))
    }

    // ── 키 유도 (HKDF-SHA256, RFC 5869) ─────────────────────────────────
    static func hmac(key: [UInt8], _ data: [UInt8]) -> [UInt8] {
        Array(HMAC<SHA256>.authenticationCode(for: data, using: SymmetricKey(data: key)))
    }

    static func hkdfExtract(salt: [UInt8], ikm: [UInt8]) -> [UInt8] { hmac(key: salt, ikm) }

    static func hkdfExpand(prk: [UInt8], info: String, count: Int) -> [UInt8] {
        var out: [UInt8] = [], t: [UInt8] = []
        var i: UInt8 = 1
        while out.count < count {
            t = hmac(key: prk, t + Array(info.utf8) + [i])
            out += t
            i += 1
        }
        return Array(out[0..<count])
    }

    static func transcript(hello: [UInt8], reply: [UInt8], reveal: [UInt8]) -> [UInt8] { sha256(hello + reply + reveal) }

    /// 페어링 모드: 6자리 확인 숫자와 저장할 페어 키.
    static func derivePair(th: [UInt8], z: [UInt8]) -> (code: String, kPair: [UInt8]) {
        let prk = hkdfExtract(salt: th, ikm: z)
        let sas = hkdfExpand(prk: prk, info: "clipa/1 sas", count: 4)
        let n = (UInt32(sas[0]) << 24 | UInt32(sas[1]) << 16 | UInt32(sas[2]) << 8 | UInt32(sas[3])) % 1_000_000
        let digits = String(n)
        let code = String(repeating: "0", count: 6 - digits.count) + digits
        return (code, hkdfExpand(prk: prk, info: "clipa/1 pair", count: keyLen))
    }

    static func deriveSession(th: [UInt8], z: [UInt8], kPair: [UInt8]) -> (c2s: [UInt8], s2c: [UInt8]) {
        let prk = hkdfExtract(salt: th, ikm: z + kPair)
        return (hkdfExpand(prk: prk, info: "clipa/1 c2s", count: keyLen), hkdfExpand(prk: prk, info: "clipa/1 s2c", count: keyLen))
    }

    // ── 프레임 ──────────────────────────────────────────────────────────
    static func be32(_ n: Int) -> [UInt8] { [UInt8(n >> 24 & 0xFF), UInt8(n >> 16 & 0xFF), UInt8(n >> 8 & 0xFF), UInt8(n & 0xFF)] }

    static func frame(_ body: [UInt8]) -> [UInt8] { be32(body.count) + body }

    static func hex(_ b: [UInt8]) -> String {
        let digits = Array("0123456789abcdef".utf8)
        var out = [UInt8]()
        out.reserveCapacity(b.count * 2)
        for x in b {
            out.append(digits[Int(x >> 4)])
            out.append(digits[Int(x & 15)])
        }
        return String(decoding: out, as: UTF8.self)
    }

    static func unhex(_ s: String) -> [UInt8]? {
        let c = Array(s.utf8)
        guard c.count % 2 == 0 else { return nil }
        func v(_ x: UInt8) -> UInt8? {
            switch x {
            case 48...57: return x - 48
            case 97...102: return x - 87
            case 65...70: return x - 55
            default: return nil
            }
        }
        var out = [UInt8]()
        out.reserveCapacity(c.count / 2)
        var i = 0
        while i < c.count {
            guard let hi = v(c[i]), let lo = v(c[i + 1]) else { return nil }
            out.append(hi << 4 | lo)
            i += 2
        }
        return out
    }

    static func randomBytes(_ n: Int) -> [UInt8] {
        var g = SystemRandomNumberGenerator()
        return (0..<n).map { _ in UInt8.random(in: 0...255, using: &g) }
    }
}

/// 연결마다 새로 만드는 ECDH P-256 임시 키.
final class Ecdh {
    private let key: P256.KeyAgreement.PrivateKey
    let pub: [UInt8]            // X9.63 비압축: 04 ‖ X ‖ Y

    init() {
        key = P256.KeyAgreement.PrivateKey()
        pub = Array(key.publicKey.x963Representation)
    }

    /// 테스트 벡터용: 고정 개인키로 만든다.
    init(d: [UInt8]) throws {
        key = try P256.KeyAgreement.PrivateKey(rawRepresentation: d)
        pub = Array(key.publicKey.x963Representation)
    }

    /// 공유 비밀의 x좌표(32바이트, big-endian). 상대 공개키가 곡선 위에 없으면 예외.
    func agree(_ peerPub: [UInt8]) throws -> [UInt8] {
        guard peerPub.count == Proto.pubLen, peerPub[0] == 4 else { throw ProtoError() }
        let pk = try P256.KeyAgreement.PublicKey(x963Representation: peerPub)
        let secret = try key.sharedSecretFromKeyAgreement(with: pk)
        return secret.withUnsafeBytes { Array($0) }
    }
}

/// 한 방향의 AES-256-GCM. nonce = 00 00 00 00 ‖ 카운터(8바이트 BE).
final class FrameCipher {
    private let key: SymmetricKey
    private var counter: UInt64

    init(key: [UInt8], counter: UInt64 = 0) {
        self.key = SymmetricKey(data: key)
        self.counter = counter
    }

    private func nextNonce() throws -> AES.GCM.Nonce {
        var n = [UInt8](repeating: 0, count: 12)
        for i in 0..<8 { n[11 - i] = UInt8(counter >> (8 * UInt64(i)) & 0xFF) }
        counter += 1
        return try AES.GCM.Nonce(data: n)
    }

    /// 길이 프리픽스까지 붙은, 바로 소켓에 쓸 수 있는 프레임을 만든다.
    func seal(type: UInt8, payload: [UInt8]) throws -> [UInt8] {
        let box = try AES.GCM.seal([type] + payload, using: key, nonce: nextNonce())
        var f = Proto.be32(1 + payload.count + Proto.tagLen)
        f.reserveCapacity(f.count + 1 + payload.count + Proto.tagLen)
        f += Array(box.ciphertext)
        f += Array(box.tag)
        return f
    }

    /// 프레임 본문(길이 프리픽스 제외)을 복호화해 [type ‖ payload]를 돌려준다. 실패하면 예외.
    func open(_ body: [UInt8]) throws -> [UInt8] {
        guard body.count >= 1 + Proto.tagLen else { throw ProtoError() }
        let n = body.count - Proto.tagLen
        let box = try AES.GCM.SealedBox(nonce: nextNonce(), ciphertext: Array(body[0..<n]), tag: Array(body[n...]))
        return Array(try AES.GCM.open(box, using: key))
    }
}
