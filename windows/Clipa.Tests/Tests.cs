// 사용법:
//   dotnet run --project windows/Clipa.Tests -- gen  protocol/vectors.json   벡터 새로 생성
//   dotnet run --project windows/Clipa.Tests -- protocol/vectors.json         벡터 검증 + 루프백 테스트
//   dotnet run --project windows/Clipa.Tests -- e2e <Clipa.exe> [menu.png] [toast.png]   실제 exe 통합 테스트 (E2E.cs)
//   dotnet run --project windows/Clipa.Tests -- interop <맥 IP>              macOS 구현과 실제 네트워크로 통신 (Interop.cs)
//   dotnet run --project windows/Clipa.Tests -- shots <Clipa.exe> <폴더> <en|ko>   스크린샷용 메뉴·알림 촬영 (tools/site/README.md)
//   dotnet run --project windows/Clipa.Tests -- mace2e <맥 IP> <앱 경로> ssh user@맥   맥의 실제 앱 통합 테스트 (MacE2E.cs)
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Clipa;

static class Tests
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok) _fail++;
    }

    static async Task<int> Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "gen") { Generate(args[1]); return 0; }
        if (args.Length >= 2 && args[0] == "e2e") return await E2E.Run(args[1], args.Length > 2 ? args[2] : null, args.Length > 3 ? args[3] : null);
        if (args.Length == 2 && args[0] == "interop") return await Interop.Run(args[1]);
        if (args.Length == 4 && args[0] == "shots") return await E2E.Shots(args[1], args[2], args[3]);
        if (args.Length >= 4 && args[0] == "mace2e") return await MacE2E.Run(args[1], args[2], args[3..]);
        if (args.Length != 1) { Console.WriteLine("usage: [gen] <vectors.json>"); return 2; }

        Console.WriteLine("[vectors]");
        Verify(args[0]);
        Console.WriteLine("[parsing]");
        Parsing();
        Console.WriteLine("[loopback]");
        await Loopback();
        // GitHub Actions 등 CI 에서는 건너뛴다: 실제 네트워크 인터페이스로 UDP 브로드캐스트가 오가야 한다.
        if (Environment.GetEnvironmentVariable("CI") == "true") Console.WriteLine("[discovery] skipped on CI");
        else
        {
            Console.WriteLine("[discovery]");
            await Discovery();
        }

        Console.WriteLine(_fail == 0 ? "\nALL PASSED" : $"\n{_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ── 벡터 ────────────────────────────────────────────────────────────
    static string H(byte[] b) => Proto.Hex(b);
    static byte[] B(JsonElement e, string name) => Convert.FromHexString(e.GetProperty(name).GetString()!);

    static void Generate(string path)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteNumber("version", 1);

            w.WriteStartArray("handshakes");
            (byte mode, string cn, string sn)[] cases =
            [
                (Proto.ModePair, "WIN-DESKTOP", "MacBook Pro"),
                (Proto.ModeSession, "거실 PC", "맥북 프로 💻"),
                (Proto.ModePair, "", "이름이-아주-긴-기기-이름이-아주-긴-기기-이름이-아주-긴-기기-이름이-아주-긴-기기"),
            ];
            foreach (var (mode, cn, sn) in cases)
            {
                using var c = new Ecdh();
                using var s = new Ecdh();
                byte[] cid = RandomNumberGenerator.GetBytes(16), sid = RandomNumberGenerator.GetBytes(16);
                byte[] cnonce = RandomNumberGenerator.GetBytes(16), snonce = RandomNumberGenerator.GetBytes(16);
                byte[]? kIn = mode == Proto.ModeSession ? RandomNumberGenerator.GetBytes(32) : null;

                byte[] commit = Proto.Commit(c.Pub, cnonce);
                byte[] hello = Proto.BuildHello(mode, cid, commit, cn);
                byte[] reply = Proto.BuildReply(sid, s.Pub, snonce, sn);
                byte[] reveal = Proto.BuildReveal(c.Pub, cnonce);
                byte[] th = Proto.Transcript(hello, reply, reveal);
                byte[] z = c.Agree(s.Pub);
                string code = "";
                byte[] kPair = kIn ?? [];
                if (mode == Proto.ModePair) Proto.DerivePair(th, z, out code, out kPair);
                Proto.DeriveSession(th, z, kPair, out byte[] c2s, out byte[] s2c);

                w.WriteStartObject();
                w.WriteNumber("mode", mode);
                w.WriteString("c_id", H(cid)); w.WriteString("c_name", cn);
                w.WriteString("c_priv", H(c.ExportD())); w.WriteString("c_pub", H(c.Pub)); w.WriteString("c_nonce", H(cnonce));
                w.WriteString("s_id", H(sid)); w.WriteString("s_name", sn);
                w.WriteString("s_priv", H(s.ExportD())); w.WriteString("s_pub", H(s.Pub)); w.WriteString("s_nonce", H(snonce));
                w.WriteString("k_pair_in", kIn == null ? "" : H(kIn));
                w.WriteString("commit", H(commit));
                w.WriteString("hello", H(hello)); w.WriteString("reply", H(reply)); w.WriteString("reveal", H(reveal));
                w.WriteString("th", H(th)); w.WriteString("z", H(z));
                w.WriteString("code", code);
                w.WriteString("k_pair", H(kPair));
                w.WriteString("k_c2s", H(c2s)); w.WriteString("k_s2c", H(s2c));
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("frames");
            (ulong counter, byte type, string text)[] frames =
            [
                (0, Proto.MPing, ""),
                (1, Proto.MClip, "hello"),
                (2, Proto.MClip, "한글 텍스트와 이모지 😀\r\n두 번째 줄\ttab"),
                (4294967296, Proto.MClip, "https://example.com/?q=clipa&x=1"),
                (7, Proto.MConfirm, ""),
            ];
            foreach (var (counter, type, text) in frames)
            {
                byte[] key = RandomNumberGenerator.GetBytes(32);
                byte[] payload = Encoding.UTF8.GetBytes(text);
                byte[] framed = new FrameCipher(key, counter).Seal(type, payload);
                w.WriteStartObject();
                w.WriteString("key", H(key));
                w.WriteNumber("counter", counter);
                w.WriteNumber("type", type);
                w.WriteString("payload", H(payload));
                w.WriteString("frame", H(framed));
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("beacons");
            (ushort port, byte flags, string name)[] beacons = [(41414, 0, "WIN-DESKTOP"), (50123, 1, "맥북 프로"), (41414, 3, "")];
            foreach (var (port, flags, name) in beacons)
            {
                byte[] id = RandomNumberGenerator.GetBytes(16);
                w.WriteStartObject();
                w.WriteString("id", H(id));
                w.WriteNumber("port", port);
                w.WriteNumber("flags", flags);
                w.WriteString("name", name);
                w.WriteString("bytes", H(Proto.BuildBeacon(id, port, flags, name)));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        File.WriteAllBytes(path, ms.ToArray());
        Console.WriteLine("wrote " + path);
    }

    static void Verify(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        int i = 0;
        foreach (JsonElement v in doc.RootElement.GetProperty("handshakes").EnumerateArray())
        {
            byte mode = v.GetProperty("mode").GetByte();
            using var c = new Ecdh(B(v, "c_priv"), B(v, "c_pub"));
            using var s = new Ecdh(B(v, "s_priv"), B(v, "s_pub"));
            byte[] commit = Proto.Commit(c.Pub, B(v, "c_nonce"));
            byte[] hello = Proto.BuildHello(mode, B(v, "c_id"), commit, v.GetProperty("c_name").GetString()!);
            byte[] reply = Proto.BuildReply(B(v, "s_id"), s.Pub, B(v, "s_nonce"), v.GetProperty("s_name").GetString()!);
            byte[] reveal = Proto.BuildReveal(c.Pub, B(v, "c_nonce"));
            byte[] th = Proto.Transcript(hello, reply, reveal);
            byte[] zc = c.Agree(s.Pub), zs = s.Agree(c.Pub);
            string code = "";
            byte[] kPair = mode == Proto.ModePair ? [] : B(v, "k_pair_in");
            if (mode == Proto.ModePair) Proto.DerivePair(th, zc, out code, out kPair);
            Proto.DeriveSession(th, zc, kPair, out byte[] c2s, out byte[] s2c);

            bool ok = H(commit) == H(B(v, "commit")) && H(hello) == H(B(v, "hello")) && H(reply) == H(B(v, "reply"))
                && H(reveal) == H(B(v, "reveal")) && H(th) == H(B(v, "th")) && H(zc) == H(B(v, "z")) && H(zs) == H(zc)
                && code == v.GetProperty("code").GetString() && H(kPair) == H(B(v, "k_pair"))
                && H(c2s) == H(B(v, "k_c2s")) && H(s2c) == H(B(v, "k_s2c"));
            Check(ok, $"handshake #{i++} (mode {mode})");
        }
        i = 0;
        foreach (JsonElement v in doc.RootElement.GetProperty("frames").EnumerateArray())
        {
            ulong counter = v.GetProperty("counter").GetUInt64();
            byte type = v.GetProperty("type").GetByte();
            byte[] framed = new FrameCipher(B(v, "key"), counter).Seal(type, B(v, "payload"));
            byte[] pt = new FrameCipher(B(v, "key"), counter).Open(B(v, "frame").AsSpan(4));
            Check(H(framed) == H(B(v, "frame")) && pt[0] == type && H(pt[1..]) == H(B(v, "payload")), $"frame #{i++}");
        }
        i = 0;
        foreach (JsonElement v in doc.RootElement.GetProperty("beacons").EnumerateArray())
        {
            byte[] bytes = Proto.BuildBeacon(B(v, "id"), v.GetProperty("port").GetUInt16(), v.GetProperty("flags").GetByte(), v.GetProperty("name").GetString()!);
            Beacon? b = Proto.ParseBeacon(B(v, "bytes"));
            Check(H(bytes) == H(B(v, "bytes")) && b != null && b.Port == v.GetProperty("port").GetUInt16()
                && b.Name == v.GetProperty("name").GetString(), $"beacon #{i++}");
        }
    }

    // ── 파싱 경계 ───────────────────────────────────────────────────────
    static void Parsing()
    {
        byte[] id = new byte[16], commit = new byte[32], pub = new byte[65], nonce = new byte[16];
        byte[] hello = Proto.BuildHello(1, id, commit, "이름");
        Check(Proto.ParseHello(hello)?.Name == "이름", "hello round trip");
        Check(Proto.ParseHello(hello.AsSpan(0, hello.Length - 1)) == null, "hello truncated → reject");
        Check(Proto.ParseHello([.. hello, 0]) == null, "hello trailing byte → reject");
        Check(Proto.ParseReply(Proto.BuildReply(id, pub, nonce, "x"))?.Name == "x", "reply round trip");
        Check(Proto.ParseReveal(Proto.BuildReveal(pub, nonce)) != null, "reveal round trip");
        Check(Proto.ParseReveal(new byte[81]) == null, "reveal wrong length → reject");
        Check(Proto.ParseBeacon("NOTCLIPA-----------------------"u8) == null, "beacon bad magic → reject");
        Check(Proto.NameBytes(new string('가', 40)).Length == 63, "name truncated at char boundary (63 bytes)");

        byte[] key = RandomNumberGenerator.GetBytes(32);
        byte[] f = new FrameCipher(key).Seal(Proto.MClip, "abc"u8);
        f[^1] ^= 1;
        bool threw = false;
        try { new FrameCipher(key).Open(f.AsSpan(4)); } catch (CryptographicException) { threw = true; }
        Check(threw, "tampered frame → reject");
        threw = false;
        byte[] g = new FrameCipher(key).Seal(Proto.MClip, "abc"u8);
        try { new FrameCipher(key, 1).Open(g.AsSpan(4)); } catch (CryptographicException) { threw = true; }
        Check(threw, "replayed/out-of-order frame → reject");

        bool bad = false;
        try { using var e = new Ecdh(); e.Agree([4, .. new byte[64]]); } catch { bad = true; }
        Check(bad, "public key not on curve → reject");
    }

    // ── 루프백 ──────────────────────────────────────────────────────────
    sealed class Peer : IDisposable
    {
        public readonly string Dir;
        public readonly Store Store;
        public readonly Node Node;
        public readonly List<string> Clips = [];
        public object? Token;
        public string? Code;
        public bool? PairResult;

        public Peer(string? dir = null, bool discovery = false, int udpPort = Proto.Port)
        {
            Dir = dir ?? Path.Combine(Path.GetTempPath(), "clipa-test-" + Guid.NewGuid().ToString("N"));
            Store = new Store(Dir);
            Node = new Node(Store, tcpPort: 0, udpPort: udpPort, discovery: discovery);
            Node.ClipReceived = t => { lock (Clips) Clips.Add(t); };
            Node.PairingPrompt = (tok, name, code) => { Token = tok; Code = code; };
            Node.PairingEnded = (tok, ok) => PairResult = ok;
            Node.Start();
        }

        public IPEndPoint Ep => new(IPAddress.Loopback, Node.TcpPort);
        public string? LastClip { get { lock (Clips) return Clips.Count == 0 ? null : Clips[^1]; } }
        public void Dispose() => Node.Dispose();
    }

    static async Task<bool> Until(Func<bool> cond, int ms = 3000)
    {
        for (int t = 0; t < ms; t += 20)
        {
            if (cond()) return true;
            await Task.Delay(20);
        }
        return cond();
    }

    static async Task Pair(Peer a, Peer b)
    {
        a.Node.EnterPairingMode();
        b.Node.EnterPairingMode();
        _ = b.Node.DialPair(a.Ep);
        await Until(() => a.Code != null && b.Code != null);
    }

    static async Task Loopback()
    {
        var dirs = new List<string>();
        try
        {
            var a = new Peer(); var b = new Peer();
            dirs.Add(a.Dir); dirs.Add(b.Dir);

            // 페어링 모드가 아니면 페어링을 받지 않는다
            b.Node.EnterPairingMode();
            await b.Node.DialPair(a.Ep);
            Check(a.Code == null && b.Code == null, "pairing refused when not in pairing mode");
            b.Node.CancelPairingMode();

            await Pair(a, b);
            Check(a.Code != null && a.Code == b.Code && a.Code!.Length == 6, $"both sides show the same code ({a.Code})");
            Check(!a.Node.Paired && !b.Node.Paired, "nothing saved before confirmation");

            a.Node.ConfirmPairing(a.Token!, true);
            await Task.Delay(200);
            Check(!a.Node.Paired && !b.Node.Paired, "nothing saved after only one side confirms");
            b.Node.ConfirmPairing(b.Token!, true);
            Check(await Until(() => a.PairResult == true && b.PairResult == true), "pairing completes after both confirm");
            Check(a.Node.Connected && b.Node.Connected && a.Node.Paired && b.Node.Paired, "paired and connected");
            Check(!a.Node.PairingMode && !b.Node.PairingMode, "pairing mode closed");
            Check(File.Exists(Path.Combine(a.Dir, "pair.key")) && !File.ReadAllBytes(Path.Combine(a.Dir, "pair.key")).AsSpan().SequenceEqual(a.Store.LoadPairKey()),
                "pair key stored encrypted (DPAPI)");

            const string text = "안녕 Clipa 😀\r\nline2";
            a.Node.SendClip(text);
            Check(await Until(() => b.LastClip == text), "clip A → B");
            b.Node.SendClip("reply");
            Check(await Until(() => a.LastClip == "reply"), "clip B → A");

            string big = new('가', Proto.MaxText / 3);   // UTF-8로 정확히 1 MiB 근처
            a.Node.SendClip(big);
            Check(await Until(() => b.LastClip == big, 5000), $"clip of {Encoding.UTF8.GetByteCount(big)} bytes");

            for (int i = 0; i < 200; i++) a.Node.SendClip("n" + i);
            Check(await Until(() => b.LastClip == "n199") && b.Clips.Skip(b.Clips.Count - 200).Select((s, i) => s == "n" + i).All(x => x),
                "200 rapid clips arrive in order");

            // 재시작 후 저장된 키로 재연결
            b.Dispose();
            Check(await Until(() => !a.Node.Connected), "A notices B went away");
            var b2 = new Peer(b.Dir);
            _ = b2.Node.DialSession(a.Ep);   // 연결이 살아 있는 동안 끝나지 않으므로 기다리지 않는다
            Check(await Until(() => a.Node.Connected && b2.Node.Connected), "reconnect with stored key (no pairing)");
            b2.Node.SendClip("after restart");
            Check(await Until(() => a.LastClip == "after restart"), "clip after reconnect");

            // 동시 접속: 양쪽이 동시에 걸어도 하나로 정리되고 계속 동작한다
            b2.Node.Kick();
            await Until(() => !a.Node.Connected && !b2.Node.Connected);
            Task t1 = a.Node.DialSession(b2.Ep), t2 = b2.Node.DialSession(a.Ep);
            await Until(() => a.Node.Connected && b2.Node.Connected);
            await Task.Delay(700);
            a.Node.SendClip("sim1"); b2.Node.SendClip("sim2");
            Check(await Until(() => b2.LastClip == "sim1" && a.LastClip == "sim2") && a.Node.Connected && b2.Node.Connected,
                "simultaneous dial settles on one connection");

            // 페어링 안 된 기기는 세션을 못 연다
            var c = new Peer(); dirs.Add(c.Dir);
            await c.Node.DialSession(a.Ep);
            Check(!c.Node.Connected, "unpaired device cannot open a session");

            // B의 ID를 훔쳤지만 키가 다른 기기: 핸드셰이크 메시지는 통과해도 인증되지 않는다
            string evilDir = Path.Combine(Path.GetTempPath(), "clipa-test-" + Guid.NewGuid().ToString("N"));
            dirs.Add(evilDir);
            Directory.CreateDirectory(evilDir);
            File.Copy(Path.Combine(b.Dir, "config.json"), Path.Combine(evilDir, "config.json"));
            var evilStore = new Store(evilDir);
            evilStore.SavePairing(a.Store.Id, "A", RandomNumberGenerator.GetBytes(32), "127.0.0.1");
            var evil = new Node(evilStore, tcpPort: 0, discovery: false);
            evil.Start();
            int before = a.Clips.Count;
            await evil.DialSession(a.Ep);
            await Task.Delay(300);
            evil.SendClip("evil");
            await Task.Delay(300);
            Check(!evil.Connected && a.Clips.Count == before, "stolen ID with wrong key is rejected");
            b2.Node.SendClip("still ok");
            Check(await Until(() => a.LastClip == "still ok"), "real session survives the attempt");
            evil.Dispose();

            // 한쪽이 취소하면 아무것도 저장되지 않는다
            var d = new Peer(); var e = new Peer();
            dirs.Add(d.Dir); dirs.Add(e.Dir);
            await Pair(d, e);
            d.Node.ConfirmPairing(d.Token!, true);
            e.Node.ConfirmPairing(e.Token!, false);
            Check(await Until(() => d.PairResult == false) && !d.Node.Paired && !e.Node.Paired && !d.Node.Connected,
                "cancel on one side → nothing saved on either");

            // 연결 해제
            a.Node.Unpair();
            Check(await Until(() => !a.Node.Connected && !b2.Node.Connected) && !a.Node.Paired && !File.Exists(Path.Combine(a.Dir, "pair.key")),
                "unpair deletes the key and drops the session");

            a.Dispose(); b2.Dispose(); c.Dispose(); d.Dispose(); e.Dispose();
        }
        finally
        {
            foreach (string dir in dirs) try { Directory.Delete(dir, true); } catch { }
        }
    }

    // ── 탐색 (같은 PC의 두 노드가 브로드캐스트로 서로를 찾는다) ─────────
    static async Task Discovery()
    {
        var a = new Peer(discovery: true, udpPort: 41499);
        var b = new Peer(discovery: true, udpPort: 41499);
        try
        {
            a.Node.EnterPairingMode();
            b.Node.EnterPairingMode();
            bool found = await Until(() => a.Code != null && b.Code != null, 8000);
            Check(found && a.Code == b.Code, "two nodes find each other by beacon and start pairing");
            if (!found) return;
            a.Node.ConfirmPairing(a.Token!, true);
            b.Node.ConfirmPairing(b.Token!, true);
            Check(await Until(() => a.Node.Connected && b.Node.Connected), "paired via discovery");

            // 연결을 끊으면 비콘으로 스스로 다시 붙는다
            a.Node.Kick();
            await Task.Delay(100);
            Check(await Until(() => a.Node.Connected && b.Node.Connected, 8000), "auto reconnect after drop");
            a.Node.SendClip("found you");
            Check(await Until(() => b.LastClip == "found you"), "clip after auto reconnect");
        }
        finally
        {
            a.Dispose(); b.Dispose();
            try { Directory.Delete(a.Dir, true); Directory.Delete(b.Dir, true); } catch { }
        }
    }
}
