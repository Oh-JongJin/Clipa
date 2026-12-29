// Clipa 프로토콜 v1 — DESIGN.md 5장. 순수 함수만 둔다 (소켓·UI 없음).
// macOS 구현(macos/Sources/Protocol.swift)과 바이트 단위로 같아야 하며,
// protocol/vectors.json 이 그 기준이다.
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Clipa;

sealed class Beacon
{
    public byte[] Id = [];
    public ushort Port;
    public byte Flags;
    public string Name = "";
}

sealed class HelloMsg
{
    public byte Version, Mode;
    public byte[] Id = [], Commit = [];
    public string Name = "";
}

sealed class ReplyMsg
{
    public byte Version;
    public byte[] Id = [], Pub = [], Nonce = [];
    public string Name = "";
}

sealed class RevealMsg
{
    public byte[] Pub = [], Nonce = [];
}

static class Proto
{
    public const int Port = 41414;
    public const byte Version = 1;
    public const int MaxText = 1 << 20;          // UTF-8 1 MiB
    public const int MaxFrame = MaxText + 64;

    public const byte THello = 0x01, TReply = 0x02, TReveal = 0x03;
    public const byte MConfirm = 0x10, MClip = 0x11, MPing = 0x12, MPong = 0x13;

    public const byte FlagPairing = 1, FlagReply = 2;
    public const byte ModeSession = 0, ModePair = 1;

    public const int IdLen = 16, NonceLen = 16, PubLen = 65, HashLen = 32, KeyLen = 32, TagLen = 16;
    const int MaxName = 63;

    static readonly byte[] Magic = "CLIPA1"u8.ToArray();

    // ── 이름 ────────────────────────────────────────────────────────────
    public static byte[] NameBytes(string name)
    {
        byte[] b = Encoding.UTF8.GetBytes(name);
        if (b.Length <= MaxName) return b;
        int n = MaxName;
        while (n > 0 && (b[n] & 0xC0) == 0x80) n--;   // 문자 중간에서 자르지 않는다
        return b.AsSpan(0, n).ToArray();
    }

    // ── 비콘 ────────────────────────────────────────────────────────────
    public static byte[] BuildBeacon(ReadOnlySpan<byte> id, ushort port, byte flags, string name)
    {
        byte[] nb = NameBytes(name);
        byte[] d = new byte[6 + IdLen + 2 + 1 + 1 + nb.Length];
        Magic.CopyTo(d, 0);
        id.CopyTo(d.AsSpan(6));
        BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(22), port);
        d[24] = flags;
        d[25] = (byte)nb.Length;
        nb.CopyTo(d, 26);
        return d;
    }

    public static Beacon? ParseBeacon(ReadOnlySpan<byte> d)
    {
        if (d.Length < 26 || !d[..6].SequenceEqual(Magic)) return null;
        int nl = d[25];
        if (nl > MaxName || d.Length != 26 + nl) return null;
        return new Beacon
        {
            Id = d.Slice(6, IdLen).ToArray(),
            Port = BinaryPrimitives.ReadUInt16BigEndian(d[22..]),
            Flags = d[24],
            Name = Encoding.UTF8.GetString(d.Slice(26, nl)),
        };
    }

    // ── 핸드셰이크 메시지 ───────────────────────────────────────────────
    public static byte[] Commit(ReadOnlySpan<byte> pub, ReadOnlySpan<byte> nonce)
    {
        Span<byte> buf = stackalloc byte[PubLen + NonceLen];
        pub.CopyTo(buf);
        nonce.CopyTo(buf[PubLen..]);
        return SHA256.HashData(buf);
    }

    public static byte[] BuildHello(byte mode, ReadOnlySpan<byte> id, ReadOnlySpan<byte> commit, string name)
    {
        byte[] nb = NameBytes(name);
        byte[] d = new byte[3 + IdLen + HashLen + 1 + nb.Length];
        d[0] = THello; d[1] = Version; d[2] = mode;
        id.CopyTo(d.AsSpan(3));
        commit.CopyTo(d.AsSpan(19));
        d[51] = (byte)nb.Length;
        nb.CopyTo(d, 52);
        return d;
    }

    public static HelloMsg? ParseHello(ReadOnlySpan<byte> d)
    {
        if (d.Length < 52 || d[0] != THello) return null;
        int nl = d[51];
        if (nl > MaxName || d.Length != 52 + nl) return null;
        return new HelloMsg
        {
            Version = d[1],
            Mode = d[2],
            Id = d.Slice(3, IdLen).ToArray(),
            Commit = d.Slice(19, HashLen).ToArray(),
            Name = Encoding.UTF8.GetString(d.Slice(52, nl)),
        };
    }

    public static byte[] BuildReply(ReadOnlySpan<byte> id, ReadOnlySpan<byte> pub, ReadOnlySpan<byte> nonce, string name)
    {
        byte[] nb = NameBytes(name);
        byte[] d = new byte[2 + IdLen + PubLen + NonceLen + 1 + nb.Length];
        d[0] = TReply; d[1] = Version;
        id.CopyTo(d.AsSpan(2));
        pub.CopyTo(d.AsSpan(18));
        nonce.CopyTo(d.AsSpan(83));
        d[99] = (byte)nb.Length;
        nb.CopyTo(d, 100);
        return d;
    }

    public static ReplyMsg? ParseReply(ReadOnlySpan<byte> d)
    {
        if (d.Length < 100 || d[0] != TReply) return null;
        int nl = d[99];
        if (nl > MaxName || d.Length != 100 + nl) return null;
        return new ReplyMsg
        {
            Version = d[1],
            Id = d.Slice(2, IdLen).ToArray(),
            Pub = d.Slice(18, PubLen).ToArray(),
            Nonce = d.Slice(83, NonceLen).ToArray(),
            Name = Encoding.UTF8.GetString(d.Slice(100, nl)),
        };
    }

    public static byte[] BuildReveal(ReadOnlySpan<byte> pub, ReadOnlySpan<byte> nonce)
    {
        byte[] d = new byte[1 + PubLen + NonceLen];
        d[0] = TReveal;
        pub.CopyTo(d.AsSpan(1));
        nonce.CopyTo(d.AsSpan(66));
        return d;
    }

    public static RevealMsg? ParseReveal(ReadOnlySpan<byte> d)
    {
        if (d.Length != 82 || d[0] != TReveal) return null;
        return new RevealMsg { Pub = d.Slice(1, PubLen).ToArray(), Nonce = d.Slice(66, NonceLen).ToArray() };
    }

    // ── 키 유도 ─────────────────────────────────────────────────────────
    public static byte[] Transcript(byte[] hello, byte[] reply, byte[] reveal)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(hello); h.AppendData(reply); h.AppendData(reveal);
        return h.GetHashAndReset();
    }

    static byte[] Info(string s) => Encoding.ASCII.GetBytes(s);

    public static void DerivePair(byte[] th, byte[] z, out string code, out byte[] kPair)
    {
        byte[] prk = HKDF.Extract(HashAlgorithmName.SHA256, z, th);
        byte[] sas = HKDF.Expand(HashAlgorithmName.SHA256, prk, 4, Info("clipa/1 sas"));
        uint n = BinaryPrimitives.ReadUInt32BigEndian(sas) % 1_000_000;
        code = n.ToString("D6");
        kPair = HKDF.Expand(HashAlgorithmName.SHA256, prk, KeyLen, Info("clipa/1 pair"));
    }

    public static void DeriveSession(byte[] th, byte[] z, byte[] kPair, out byte[] c2s, out byte[] s2c)
    {
        byte[] ikm = new byte[z.Length + kPair.Length];
        z.CopyTo(ikm, 0);
        kPair.CopyTo(ikm, z.Length);
        byte[] prk = HKDF.Extract(HashAlgorithmName.SHA256, ikm, th);
        c2s = HKDF.Expand(HashAlgorithmName.SHA256, prk, KeyLen, Info("clipa/1 c2s"));
        s2c = HKDF.Expand(HashAlgorithmName.SHA256, prk, KeyLen, Info("clipa/1 s2c"));
    }

    // ── 프레임 ──────────────────────────────────────────────────────────
    public static byte[] Frame(byte[] body)
    {
        byte[] f = new byte[4 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(f, (uint)body.Length);
        body.CopyTo(f, 4);
        return f;
    }

    public static string Hex(ReadOnlySpan<byte> b) => Convert.ToHexString(b).ToLowerInvariant();
}

/// <summary>연결마다 새로 만드는 ECDH P-256 임시 키.</summary>
sealed class Ecdh : IDisposable
{
    readonly ECDiffieHellman _k;
    public readonly byte[] Pub;      // X9.63 비압축: 04 ‖ X ‖ Y

    public Ecdh()
    {
        _k = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        Pub = Encode(_k.ExportParameters(false).Q);
    }

    /// <summary>테스트 벡터용: 고정 개인키로 만든다.</summary>
    public Ecdh(byte[] d, byte[] pub)
    {
        _k = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = d,
            Q = Decode(pub),
        });
        Pub = pub;
    }

    public byte[] ExportD() => _k.ExportParameters(true).D!;

    /// <summary>공유 비밀의 x좌표(32바이트, big-endian). 상대 공개키가 곡선 위에 없으면 예외.</summary>
    public byte[] Agree(byte[] peerPub)
    {
        using var other = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = Decode(peerPub),
        });
        return _k.DeriveRawSecretAgreement(other.PublicKey);
    }

    static byte[] Encode(ECPoint q)
    {
        byte[] p = new byte[Proto.PubLen];
        p[0] = 4;
        q.X!.CopyTo(p, 1 + 32 - q.X.Length);
        q.Y!.CopyTo(p, 33 + 32 - q.Y.Length);
        return p;
    }

    static ECPoint Decode(byte[] p)
    {
        if (p.Length != Proto.PubLen || p[0] != 4) throw new CryptographicException();
        return new ECPoint { X = p.AsSpan(1, 32).ToArray(), Y = p.AsSpan(33, 32).ToArray() };
    }

    public void Dispose() => _k.Dispose();
}

/// <summary>한 방향의 AES-256-GCM. nonce = 00 00 00 00 ‖ 카운터(8바이트 BE).</summary>
sealed class FrameCipher : IDisposable
{
    readonly AesGcm _aes;
    ulong _counter;

    public FrameCipher(byte[] key, ulong counter = 0)
    {
        _aes = new AesGcm(key, Proto.TagLen);
        _counter = counter;
    }

    void NextNonce(Span<byte> nonce)
    {
        nonce.Clear();
        BinaryPrimitives.WriteUInt64BigEndian(nonce[4..], _counter++);
    }

    /// <summary>길이 프리픽스까지 붙은, 바로 소켓에 쓸 수 있는 프레임을 만든다.</summary>
    public byte[] Seal(byte type, ReadOnlySpan<byte> payload)
    {
        int ptLen = 1 + payload.Length;
        byte[] pt = new byte[ptLen];
        pt[0] = type;
        payload.CopyTo(pt.AsSpan(1));

        byte[] f = new byte[4 + ptLen + Proto.TagLen];
        BinaryPrimitives.WriteUInt32BigEndian(f, (uint)(ptLen + Proto.TagLen));
        Span<byte> nonce = stackalloc byte[12];
        NextNonce(nonce);
        _aes.Encrypt(nonce, pt, f.AsSpan(4, ptLen), f.AsSpan(4 + ptLen, Proto.TagLen));
        return f;
    }

    /// <summary>프레임 본문(길이 프리픽스 제외)을 복호화해 [type ‖ payload]를 돌려준다. 실패하면 예외.</summary>
    public byte[] Open(ReadOnlySpan<byte> body)
    {
        if (body.Length < 1 + Proto.TagLen) throw new CryptographicException();
        int ptLen = body.Length - Proto.TagLen;
        byte[] pt = new byte[ptLen];
        Span<byte> nonce = stackalloc byte[12];
        NextNonce(nonce);
        _aes.Decrypt(nonce, body[..ptLen], body[ptLen..], pt);
        return pt;
    }

    public void Dispose() => _aes.Dispose();
}
