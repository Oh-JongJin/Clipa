// 네트워크 코어 — DESIGN.md 5~6장. 탐색(UDP), 세션(TCP), 페어링.
// UI·클립보드를 모른다. 이벤트는 스레드 풀에서 호출되므로 받는 쪽이 UI 스레드로 넘겨야 한다.
using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Clipa;

static class Wire
{
    public static async Task SendAsync(Socket s, byte[] data, CancellationToken ct = default)
    {
        int off = 0;
        while (off < data.Length)
            off += await s.SendAsync(data.AsMemory(off), SocketFlags.None, ct);
    }

    static async Task ReadExactAsync(Socket s, Memory<byte> buf, CancellationToken ct)
    {
        while (buf.Length > 0)
        {
            int n = await s.ReceiveAsync(buf, SocketFlags.None, ct);
            if (n == 0) throw new IOException("closed");
            buf = buf[n..];
        }
    }

    /// <summary>프레임 본문(길이 프리픽스 제외)을 읽는다.</summary>
    public static async Task<byte[]> ReadFrameAsync(Socket s, CancellationToken ct = default)
    {
        byte[] head = new byte[4];
        await ReadExactAsync(s, head, ct);
        uint len = BinaryPrimitives.ReadUInt32BigEndian(head);
        if (len == 0 || len > Proto.MaxFrame) throw new IOException("frame");
        byte[] body = new byte[len];
        await ReadExactAsync(s, body, ct);
        return body;
    }
}

sealed class Conn(Socket sock, bool dialed)
{
    public readonly Socket Sock = sock;
    public readonly bool Dialed = dialed;       // 내가 건 연결인가
    public IPEndPoint? Remote;
    public byte[] PeerId = [];
    public string PeerName = "";
    public bool Pairing, LocalOk, RemoteOk;
    public volatile bool Authenticated;
    public byte[]? KPair;
    public string Code = "";
    public FrameCipher? Tx, Rx;
    public long Created, LastRx, LastTx;
    readonly SemaphoreSlim _send = new(1, 1);
    int _closed;

    public async Task SendAsync(byte type, ReadOnlyMemory<byte> payload)
    {
        await _send.WaitAsync();
        try
        {
            // 암호화와 전송을 같은 잠금 안에서 해야 카운터 순서가 지켜진다.
            await Wire.SendAsync(Sock, Tx!.Seal(type, payload.Span));
            LastTx = Environment.TickCount64;
        }
        finally { _send.Release(); }
    }

    public void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        try { Sock.Dispose(); } catch { }
    }
}

sealed class Node : IDisposable
{
    const int BeaconMs = 3000, PingMs = 10000, DeadMs = 25000, HandshakeMs = 5000;
    const int PairingModeMs = 120000, PairConfirmMs = 60000, SimultaneousMs = 5000, PairGraceMs = 1500;

    /// <summary>상대가 보낸 클립보드 텍스트.</summary>
    public Action<string>? ClipReceived;
    /// <summary>연결·페어링 상태가 바뀜 (아이콘·메뉴 갱신용).</summary>
    public Action? StateChanged;
    /// <summary>(토큰, 상대 이름, 6자리 숫자) 확인 대화상자를 띄울 것. 결과는 ConfirmPairing(토큰, ok).</summary>
    public Action<object, string, string>? PairingPrompt;
    /// <summary>(토큰, 성공 여부) 페어링 시도가 끝남.</summary>
    public Action<object, bool>? PairingEnded;
    /// <summary>페어링 모드가 상대를 못 찾고 시간 초과로 닫힘.</summary>
    public Action? PairingModeExpired;

    readonly Store _store;
    readonly int _udpPort;
    readonly bool _discovery;
    readonly object _gate = new();
    readonly HashSet<string> _rejected = [];
    int _tcpPort;
    Socket? _udp, _listener;
    Conn? _session, _pairConn;
    bool _dialing, _pairDialing, _pairDialAbandoned, _pairDialScheduled;
    volatile bool _stopped;
    long _pairingUntil, _pairDeadline, _lastBeacon, _nextDirect;
    int _directBackoff = 3000, _directIndex;

    static long Now => Environment.TickCount64;
    static bool Less(byte[] a, byte[] b) => a.AsSpan().SequenceCompareTo(b) < 0;

    public Node(Store store, int tcpPort = Proto.Port, int udpPort = Proto.Port, bool discovery = true)
    {
        _store = store;
        _tcpPort = tcpPort;
        _udpPort = udpPort;
        _discovery = discovery;
    }

    public int TcpPort => _tcpPort;
    public bool Connected { get { lock (_gate) return _session != null; } }
    public bool Paired => _store.PeerId != null;
    public string? PeerName => _store.PeerName;
    public bool PairingMode { get { lock (_gate) return _pairingUntil != 0; } }

    // ── 시작 / 종료 ─────────────────────────────────────────────────────
    public void Start()
    {
        _listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try { _listener.Bind(new IPEndPoint(IPAddress.Any, _tcpPort)); }
        catch (SocketException)
        {
            // 포트가 사용 중이면 임의 포트. 실제 포트는 비콘에 실린다.
            _listener.Dispose();
            _listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            _listener.Bind(new IPEndPoint(IPAddress.Any, 0));
        }
        _tcpPort = ((IPEndPoint)_listener.LocalEndPoint!).Port;
        _listener.Listen(4);
        _ = AcceptLoop();

        if (_discovery)
        {
            try
            {
                var u = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                u.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                u.EnableBroadcast = true;
                // Windows: 닫힌 포트로 보낸 뒤 ICMP 응답이 오면 수신이 WSAECONNRESET으로 깨지는 동작을 끈다.
                try { u.IOControl(unchecked((int)0x9800000C), [0, 0, 0, 0], null); } catch { }
                u.Bind(new IPEndPoint(IPAddress.Any, _udpPort));
                _udp = u;
                _ = UdpLoop(u);
            }
            catch (SocketException) { /* 탐색 없이도 마지막 IP·peer_host 로 연결은 된다 */ }
        }
        _ = TickLoop();
    }

    public void Dispose()
    {
        _stopped = true;
        Conn? s, p;
        lock (_gate) { s = _session; p = _pairConn; }
        s?.Close();
        p?.Close();
        try { _listener?.Dispose(); } catch { }
        try { _udp?.Dispose(); } catch { }
    }

    // ── 바깥에서 부르는 동작 ────────────────────────────────────────────
    public void SendClip(string text)
    {
        Conn? c;
        lock (_gate) c = _session;
        if (c != null) _ = SafeSend(c, Proto.MClip, Encoding.UTF8.GetBytes(text));
    }

    public void EnterPairingMode()
    {
        lock (_gate)
        {
            _pairingUntil = Now + PairingModeMs;
            _rejected.Clear();
            _lastBeacon = 0;
        }
        SendBeacon();
        StateChanged?.Invoke();
    }

    public void CancelPairingMode()
    {
        Conn? p;
        lock (_gate) { _pairingUntil = 0; p = _pairConn; }
        p?.Close();
        StateChanged?.Invoke();
    }

    public void ConfirmPairing(object token, bool ok)
    {
        Conn? c;
        lock (_gate)
        {
            c = _pairConn;
            if (c == null || !ReferenceEquals(c, token)) return;   // 이미 끝난 시도
            if (ok) c.LocalOk = true;
            else _rejected.Add(Proto.Hex(c.PeerId));
        }
        if (!ok) { c.Close(); return; }
        _ = ConfirmAsync(c);
    }

    async Task ConfirmAsync(Conn c)
    {
        await SafeSend(c, Proto.MConfirm, default);
        TryCompletePairing(c);
    }

    public void Unpair()
    {
        Conn? s;
        lock (_gate) { s = _session; _session = null; }
        _store.ClearPairing();
        s?.Close();
        StateChanged?.Invoke();
    }

    /// <summary>절전에서 깨어났을 때: 죽었을 연결을 버리고 바로 다시 찾는다.</summary>
    public void Kick()
    {
        Conn? s;
        lock (_gate)
        {
            s = _session;
            _nextDirect = 0;
            _directBackoff = 3000;
            _lastBeacon = 0;
        }
        s?.Close();
    }

    // ── TCP 수신 ────────────────────────────────────────────────────────
    async Task AcceptLoop()
    {
        while (!_stopped)
        {
            Socket s;
            try { s = await _listener!.AcceptAsync(); }
            catch
            {
                if (_stopped) return;
                await Task.Delay(200);
                continue;
            }
            _ = HandleInbound(s);
        }
    }

    async Task HandleInbound(Socket s)
    {
        var conn = new Conn(s, dialed: false);
        try
        {
            s.NoDelay = true;
            conn.Remote = (IPEndPoint)s.RemoteEndPoint!;
            using var cts = new CancellationTokenSource(HandshakeMs);
            await ServerHandshake(conn, cts.Token);
        }
        catch { conn.Close(); return; }
        await AfterHandshake(conn);
    }

    async Task ServerHandshake(Conn conn, CancellationToken ct)
    {
        byte[] hello = await Wire.ReadFrameAsync(conn.Sock, ct);
        HelloMsg h = Proto.ParseHello(hello) ?? throw new IOException();
        if (h.Version != Proto.Version || h.Id.AsSpan().SequenceEqual(_store.Id)) throw new IOException();

        bool pairing = h.Mode == Proto.ModePair;
        byte[]? kPair = null;
        lock (_gate)
        {
            if (pairing)
            {
                if (_pairingUntil == 0 || _pairConn != null || _rejected.Contains(Proto.Hex(h.Id))) throw new IOException();
                // 내가 걸고 있는데 상대의 연결이 먼저 도착했다 = 내 쪽에서는 상대에게 닿지 못하고 있다
                // (예: 상대의 방화벽이 수신을 막음). 받은 연결을 쓰고 내가 걸던 것은 버린다.
                if (_pairDialing) _pairDialAbandoned = true;
            }
            else
            {
                if (h.Mode != Proto.ModeSession) throw new IOException();
                byte[]? peer = _store.PeerId;
                if (peer == null || !h.Id.AsSpan().SequenceEqual(peer)) throw new IOException();
            }
        }
        if (!pairing) kPair = _store.LoadPairKey() ?? throw new IOException();

        using var ecdh = new Ecdh();
        byte[] nonce = RandomNumberGenerator.GetBytes(Proto.NonceLen);
        byte[] reply = Proto.BuildReply(_store.Id, ecdh.Pub, nonce, _store.Name);
        await Wire.SendAsync(conn.Sock, Proto.Frame(reply), ct);

        byte[] reveal = await Wire.ReadFrameAsync(conn.Sock, ct);
        RevealMsg r = Proto.ParseReveal(reveal) ?? throw new IOException();
        if (!CryptographicOperations.FixedTimeEquals(Proto.Commit(r.Pub, r.Nonce), h.Commit)) throw new IOException();

        byte[] z = ecdh.Agree(r.Pub);
        byte[] th = Proto.Transcript(hello, reply, reveal);
        if (pairing)
        {
            Proto.DerivePair(th, z, out conn.Code, out kPair);
            conn.KPair = kPair;
            conn.Pairing = true;
        }
        Proto.DeriveSession(th, z, kPair!, out byte[] c2s, out byte[] s2c);
        conn.Tx = new FrameCipher(s2c);
        conn.Rx = new FrameCipher(c2s);
        conn.PeerId = h.Id;
        conn.PeerName = h.Name;
    }

    // ── TCP 발신 ────────────────────────────────────────────────────────
    async Task ClientHandshake(Conn conn, bool pairing, CancellationToken ct)
    {
        byte[]? kPair = null, expect = null;
        if (!pairing)
        {
            expect = _store.PeerId ?? throw new IOException();
            kPair = _store.LoadPairKey() ?? throw new IOException();
        }

        using var ecdh = new Ecdh();
        byte[] nonce = RandomNumberGenerator.GetBytes(Proto.NonceLen);
        byte[] hello = Proto.BuildHello(pairing ? Proto.ModePair : Proto.ModeSession, _store.Id,
            Proto.Commit(ecdh.Pub, nonce), _store.Name);
        await Wire.SendAsync(conn.Sock, Proto.Frame(hello), ct);

        byte[] reply = await Wire.ReadFrameAsync(conn.Sock, ct);
        ReplyMsg r = Proto.ParseReply(reply) ?? throw new IOException();
        if (r.Version != Proto.Version || r.Id.AsSpan().SequenceEqual(_store.Id)) throw new IOException();
        if (expect != null && !r.Id.AsSpan().SequenceEqual(expect)) throw new IOException();

        byte[] reveal = Proto.BuildReveal(ecdh.Pub, nonce);
        await Wire.SendAsync(conn.Sock, Proto.Frame(reveal), ct);

        byte[] z = ecdh.Agree(r.Pub);
        byte[] th = Proto.Transcript(hello, reply, reveal);
        if (pairing)
        {
            Proto.DerivePair(th, z, out conn.Code, out kPair);
            conn.KPair = kPair;
            conn.Pairing = true;
        }
        Proto.DeriveSession(th, z, kPair!, out byte[] c2s, out byte[] s2c);
        conn.Tx = new FrameCipher(c2s);
        conn.Rx = new FrameCipher(s2c);
        conn.PeerId = r.Id;
        conn.PeerName = r.Name;
    }

    async Task<Conn?> Dial(IPEndPoint ep, bool pairing)
    {
        var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        var conn = new Conn(s, dialed: true) { Remote = ep };
        try
        {
            using var cts = new CancellationTokenSource(HandshakeMs);
            await s.ConnectAsync(ep, cts.Token);
            await ClientHandshake(conn, pairing, cts.Token);
            return conn;
        }
        catch { conn.Close(); return null; }
    }

    internal async Task DialSession(IPEndPoint ep)
    {
        lock (_gate)
        {
            if (_dialing || _stopped || _store.PeerId == null) return;
            _dialing = true;
        }
        Conn? conn;
        try { conn = await Dial(ep, pairing: false); }
        finally { lock (_gate) _dialing = false; }
        if (conn != null) await AfterHandshake(conn);
    }

    internal async Task DialPair(IPEndPoint ep)
    {
        lock (_gate)
        {
            if (_pairingUntil == 0 || _pairConn != null || _pairDialing || _stopped) return;
            _pairDialing = true;
            _pairDialAbandoned = false;
        }
        Conn? conn;
        try { conn = await Dial(ep, pairing: true); }
        finally { lock (_gate) _pairDialing = false; }
        if (conn != null) await AfterHandshake(conn);
    }

    // ── 연결 수명 ───────────────────────────────────────────────────────
    async Task AfterHandshake(Conn conn)
    {
        conn.Created = conn.LastRx = conn.LastTx = Now;
        if (conn.Pairing)
        {
            bool ok;
            lock (_gate)
            {
                ok = _pairingUntil != 0 && _pairConn == null && !(conn.Dialed && _pairDialAbandoned)
                     && !_rejected.Contains(Proto.Hex(conn.PeerId));
                if (ok) { _pairConn = conn; _pairDeadline = Now + PairConfirmMs; }
            }
            if (!ok) { conn.Close(); return; }
            PairingPrompt?.Invoke(conn, conn.PeerName, conn.Code);
        }
        else
        {
            // 첫 암호화 프레임이 서로에게 페어 키를 가졌다는 증명이 된다.
            _ = SafeSend(conn, Proto.MPing, default);
            _ = Task.Delay(HandshakeMs).ContinueWith(_ => { if (!conn.Authenticated) conn.Close(); });
        }
        await ReadLoop(conn);
    }

    async Task ReadLoop(Conn conn)
    {
        try
        {
            while (true)
            {
                byte[] body = await Wire.ReadFrameAsync(conn.Sock);
                byte[] pt = conn.Rx!.Open(body);          // 실패하면 예외 → 연결 종료
                conn.LastRx = Now;

                if (!conn.Authenticated && !conn.Pairing)
                {
                    conn.Authenticated = true;
                    if (!Adopt(conn)) return;
                }

                switch (pt[0])
                {
                    case Proto.MPing:
                        _ = SafeSend(conn, Proto.MPong, default);
                        break;
                    case Proto.MConfirm:
                        if (conn.Pairing) { conn.RemoteOk = true; TryCompletePairing(conn); }
                        break;
                    case Proto.MClip:
                        bool current;
                        lock (_gate) current = _session == conn;
                        if (current) ClipReceived?.Invoke(Encoding.UTF8.GetString(pt, 1, pt.Length - 1));
                        break;
                }
            }
        }
        catch { }
        finally
        {
            conn.Close();
            OnClosed(conn);
        }
    }

    async Task SafeSend(Conn c, byte type, ReadOnlyMemory<byte> payload)
    {
        try { await c.SendAsync(type, payload); }
        catch { c.Close(); }
    }

    /// <summary>인증된 연결을 현재 세션으로 삼는다. 동시 접속에서 진 연결이면 닫고 false.</summary>
    bool Adopt(Conn conn, bool force = false)
    {
        Conn? drop = null;
        lock (_gate)
        {
            Conn? old = _session;
            if (old != null && old != conn)
            {
                if (!force && old.Dialed != conn.Dialed && Now - old.Created < SimultaneousMs)
                {
                    // 동시 접속: ID가 작은 쪽이 건 연결만 남긴다. 양쪽이 같은 결론을 낸다.
                    bool iAmSmaller = Less(_store.Id, conn.PeerId);
                    drop = old.Dialed == iAmSmaller ? conn : old;
                }
                else drop = old;   // 그 외에는 새 연결이 죽은 연결을 대체한다.
            }
            if (drop != conn)
            {
                conn.Created = Now;
                _session = conn;
                _directBackoff = 3000;
            }
        }
        drop?.Close();
        if (drop == conn) return false;

        if (conn.Remote != null)
        {
            // 내가 건 연결이면 상대의 수신 포트를 안다. 받은 연결이면 기본 포트로 가정한다.
            int port = conn.Dialed ? conn.Remote.Port : Proto.Port;
            _store.SetLastHost($"{conn.Remote.Address}:{port}");
        }
        StateChanged?.Invoke();
        return true;
    }

    void TryCompletePairing(Conn conn)
    {
        lock (_gate)
        {
            if (_pairConn != conn || !conn.LocalOk || !conn.RemoteOk) return;
            int port = conn.Dialed ? conn.Remote!.Port : Proto.Port;
            _store.SavePairing(conn.PeerId, conn.PeerName, conn.KPair!, $"{conn.Remote!.Address}:{port}");
            _pairConn = null;
            _pairingUntil = 0;
            _rejected.Clear();
            conn.Pairing = false;
            conn.Authenticated = true;
        }
        Adopt(conn, force: true);
        PairingEnded?.Invoke(conn, true);
    }

    void OnClosed(Conn conn)
    {
        bool wasSession = false, wasPair = false;
        lock (_gate)
        {
            if (_session == conn)
            {
                _session = null;
                wasSession = true;
                _nextDirect = Now + 300;
                _directBackoff = 3000;
                _lastBeacon = 0;
            }
            if (_pairConn == conn) { _pairConn = null; wasPair = true; }
        }
        if (_stopped) return;
        if (wasPair) PairingEnded?.Invoke(conn, false);
        if (wasSession || wasPair) StateChanged?.Invoke();
    }

    // ── 탐색 ────────────────────────────────────────────────────────────
    async Task UdpLoop(Socket u)
    {
        byte[] buf = new byte[512];
        var any = new IPEndPoint(IPAddress.Any, 0);
        while (!_stopped)
        {
            try
            {
                var r = await u.ReceiveFromAsync(buf, SocketFlags.None, any);
                OnBeacon(Proto.ParseBeacon(buf.AsSpan(0, r.ReceivedBytes)), (IPEndPoint)r.RemoteEndPoint);
            }
            catch (ObjectDisposedException) { return; }
            catch (SocketException)
            {
                if (_stopped) return;
                await Task.Delay(100);
            }
        }
    }

    void OnBeacon(Beacon? b, IPEndPoint from)
    {
        if (b == null || b.Id.AsSpan().SequenceEqual(_store.Id)) return;
        bool pairFlag = (b.Flags & Proto.FlagPairing) != 0;
        bool interesting = false, dialSession = false, dialPair = false;
        lock (_gate)
        {
            byte[]? peer = _store.PeerId;
            if (peer != null && b.Id.AsSpan().SequenceEqual(peer))
            {
                interesting = true;
                // 상대가 비콘을 보낸다 = 상대는 끊겼다고 본다. 내 연결이 살아 있어 보여도 죽은 것이다.
                if (_session == null || (!pairFlag && Now - _session.Created > SimultaneousMs)) dialSession = true;
            }
            if (_pairingUntil != 0 && pairFlag && !_rejected.Contains(Proto.Hex(b.Id)))
            {
                interesting = true;
                if (_pairConn == null && !_pairDialing) dialPair = true;
            }
        }
        if (!interesting) return;

        // 브로드캐스트가 한 방향만 통하는 네트워크 대비: 유니캐스트로 한 번 응답한다.
        if ((b.Flags & Proto.FlagReply) == 0) SendBeacon(from);

        var ep = new IPEndPoint(from.Address, b.Port);
        if (dialPair)
        {
            // 동시에 걸지 않도록 ID가 작은 쪽이 바로 건다. 큰 쪽은 잠깐 기다렸다가,
            // 그때까지 연결이 안 왔으면(작은 쪽이 나에게 닿지 못하는 경우) 직접 건다.
            if (Less(_store.Id, b.Id)) _ = DialPair(ep);
            else _ = DialPairLater(ep);
        }
        else if (dialSession) _ = DialSession(ep);
    }

    async Task DialPairLater(IPEndPoint ep)
    {
        lock (_gate)
        {
            if (_pairDialScheduled) return;
            _pairDialScheduled = true;
        }
        await Task.Delay(PairGraceMs);
        lock (_gate) _pairDialScheduled = false;
        await DialPair(ep);
    }

    void SendBeacon(IPEndPoint? replyTo = null)
    {
        Socket? u = _udp;
        if (u == null) return;
        byte flags = 0;
        lock (_gate) if (_pairingUntil != 0) flags |= Proto.FlagPairing;
        if (replyTo != null) flags |= Proto.FlagReply;
        byte[] data = Proto.BuildBeacon(_store.Id, (ushort)_tcpPort, flags, _store.Name);

        if (replyTo != null)
        {
            try { u.SendTo(data, replyTo); } catch { }
            return;
        }
        foreach (IPAddress a in BroadcastTargets())
        {
            try { u.SendTo(data, new IPEndPoint(a, _udpPort)); } catch { }
        }
    }

    /// <summary>255.255.255.255 와, 활성 인터페이스마다 그 서브넷의 브로드캐스트 주소.</summary>
    static List<IPAddress> BroadcastTargets()
    {
        var list = new List<IPAddress> { IPAddress.Broadcast };
        try
        {
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    byte[] ip = ua.Address.GetAddressBytes(), mask = ua.IPv4Mask.GetAddressBytes();
                    if (mask[0] == 0) continue;
                    for (int i = 0; i < 4; i++) ip[i] |= (byte)~mask[i];
                    var bc = new IPAddress(ip);
                    if (!list.Contains(bc)) list.Add(bc);
                }
            }
        }
        catch { }
        return list;
    }

    // ── 주기 작업 (1초) ─────────────────────────────────────────────────
    async Task TickLoop()
    {
        while (!_stopped)
        {
            await Task.Delay(1000);
            try { Tick(); } catch { }
        }
    }

    void Tick()
    {
        long now = Now;
        Conn? dead = null, ping = null, stalePair = null;
        bool beacon = false, expired = false;
        string? direct = null;
        lock (_gate)
        {
            if (_pairingUntil != 0 && now > _pairingUntil && _pairConn == null)
            {
                _pairingUntil = 0;
                _rejected.Clear();
                expired = true;
            }
            if (_pairConn != null && now > _pairDeadline) stalePair = _pairConn;

            Conn? s = _session;
            if (s != null)
            {
                if (now - s.LastRx > DeadMs) dead = s;
                else if (now - s.LastTx > PingMs) ping = s;
            }

            bool paired = _store.PeerId != null;
            if (((paired && s == null) || _pairingUntil != 0) && now - _lastBeacon >= BeaconMs)
            {
                beacon = true;
                _lastBeacon = now;
            }
            if (paired && s == null && !_dialing && now >= _nextDirect)
            {
                // peer_host(직접 적은 주소)와 last_host(마지막으로 연결됐던 주소)를 번갈아 시도한다.
                string?[] hosts = [_store.PeerHost, _store.LastHost];
                direct = hosts[_directIndex++ & 1] ?? hosts[_directIndex & 1];
                _nextDirect = now + _directBackoff;
                _directBackoff = Math.Min(_directBackoff * 2, 30000);
            }
        }
        dead?.Close();
        stalePair?.Close();
        if (ping != null) _ = SafeSend(ping, Proto.MPing, default);
        if (beacon) SendBeacon();
        if (direct != null) _ = DialHost(direct);
        if (expired)
        {
            PairingModeExpired?.Invoke();
            StateChanged?.Invoke();
        }
    }

    async Task DialHost(string host)
    {
        try
        {
            int port = Proto.Port;
            int colon = host.LastIndexOf(':');
            if (colon > 0 && int.TryParse(host.AsSpan(colon + 1), out int p))
            {
                port = p;
                host = host[..colon];
            }
            if (!IPAddress.TryParse(host, out IPAddress? ip))
            {
                IPAddress[] found = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork);
                if (found.Length == 0) return;
                ip = found[0];
            }
            await DialSession(new IPEndPoint(ip, port));
        }
        catch { }
    }
}
