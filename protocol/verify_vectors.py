"""vectors.json 을 C#/Swift 구현과 무관하게 다시 계산해 검증한다.

    pip install cryptography
    python protocol/verify_vectors.py

DESIGN.md 5장의 명세만 보고 작성한 제3의 구현이다. 여기서 통과하면
벡터가 명세와 일치한다는 뜻이고, 각 플랫폼 구현은 이 벡터를 통과하면 된다.
"""
import hashlib
import json
import struct
import sys
from pathlib import Path

from cryptography.hazmat.primitives import hashes, hmac
from cryptography.hazmat.primitives.asymmetric import ec
from cryptography.hazmat.primitives.ciphers.aead import AESGCM
from cryptography.hazmat.primitives.kdf.hkdf import HKDFExpand

fails = 0


def check(ok, what):
    global fails
    print(("  ok   " if ok else "  FAIL ") + what)
    if not ok:
        fails += 1


def extract(salt, ikm):
    h = hmac.HMAC(salt, hashes.SHA256())
    h.update(ikm)
    return h.finalize()


def expand(prk, info, n):
    return HKDFExpand(hashes.SHA256(), n, info).derive(prk)


def name_bytes(name):
    b = name.encode("utf-8")
    if len(b) <= 63:
        return b
    n = 63
    while n > 0 and (b[n] & 0xC0) == 0x80:
        n -= 1
    return b[:n]


def priv(d_hex):
    return ec.derive_private_key(int(d_hex, 16), ec.SECP256R1())


def pub(b):
    return ec.EllipticCurvePublicKey.from_encoded_point(ec.SECP256R1(), b)


v = json.loads((Path(__file__).parent / "vectors.json").read_text(encoding="utf-8"))
H = bytes.fromhex

for i, t in enumerate(v["handshakes"]):
    c_pub, s_pub, c_nonce, s_nonce = H(t["c_pub"]), H(t["s_pub"]), H(t["c_nonce"]), H(t["s_nonce"])
    cn, sn = name_bytes(t["c_name"]), name_bytes(t["s_name"])

    commit = hashlib.sha256(c_pub + c_nonce).digest()
    hello = bytes([0x01, 1, t["mode"]]) + H(t["c_id"]) + commit + bytes([len(cn)]) + cn
    reply = bytes([0x02, 1]) + H(t["s_id"]) + s_pub + s_nonce + bytes([len(sn)]) + sn
    reveal = bytes([0x03]) + c_pub + c_nonce
    th = hashlib.sha256(hello + reply + reveal).digest()

    z = priv(t["c_priv"]).exchange(ec.ECDH(), pub(s_pub))
    z2 = priv(t["s_priv"]).exchange(ec.ECDH(), pub(c_pub))

    if t["mode"] == 1:
        prk_p = extract(th, z)
        code = "%06d" % (struct.unpack(">I", expand(prk_p, b"clipa/1 sas", 4))[0] % 1000000)
        k_pair = expand(prk_p, b"clipa/1 pair", 32)
    else:
        code = ""
        k_pair = H(t["k_pair_in"])
    prk_s = extract(th, z + k_pair)
    c2s = expand(prk_s, b"clipa/1 c2s", 32)
    s2c = expand(prk_s, b"clipa/1 s2c", 32)

    check(
        commit == H(t["commit"]) and hello == H(t["hello"]) and reply == H(t["reply"]) and reveal == H(t["reveal"])
        and th == H(t["th"]) and z == H(t["z"]) and z == z2 and code == t["code"] and k_pair == H(t["k_pair"])
        and c2s == H(t["k_c2s"]) and s2c == H(t["k_s2c"]),
        "handshake #%d (mode %d)" % (i, t["mode"]),
    )

for i, t in enumerate(v["frames"]):
    nonce = b"\0\0\0\0" + struct.pack(">Q", t["counter"])
    pt = bytes([t["type"]]) + H(t["payload"])
    body = AESGCM(H(t["key"])).encrypt(nonce, pt, None)      # 암호문 ‖ 태그(16)
    frame = struct.pack(">I", len(body)) + body
    opened = AESGCM(H(t["key"])).decrypt(nonce, H(t["frame"])[4:], None)
    check(frame == H(t["frame"]) and opened == pt, "frame #%d" % i)

for i, t in enumerate(v["beacons"]):
    nb = name_bytes(t["name"])
    b = b"CLIPA1" + H(t["id"]) + struct.pack(">H", t["port"]) + bytes([t["flags"], len(nb)]) + nb
    check(b == H(t["bytes"]), "beacon #%d" % i)

print("\nALL PASSED" if fails == 0 else "\n%d FAILED" % fails)
sys.exit(1 if fails else 0)
