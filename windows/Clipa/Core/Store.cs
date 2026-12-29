// 설정과 페어 키 저장 — DESIGN.md 6.3.
// config.json 에는 비밀이 없다. 페어 키는 DPAPI(CurrentUser)로 암호화해 pair.key 에 둔다.
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Clipa;

sealed unsafe partial class Store
{
    readonly string _dir;
    readonly object _lock = new();
    byte[]? _key;

    public byte[] Id { get; private set; } = [];
    public string Name { get; private set; } = "";
    public byte[]? PeerId { get; private set; }
    public string? PeerName { get; private set; }
    /// <summary>마지막으로 연결됐던 "ip:port".</summary>
    public string? LastHost { get; private set; }
    /// <summary>사용자가 직접 적는 주소 (브로드캐스트가 막힌 네트워크용).</summary>
    public string? PeerHost { get; private set; }
    /// <summary>상대가 복사한 텍스트를 받았을 때 알림을 띄울지.</summary>
    public bool Notify { get; private set; } = true;

    string ConfigPath => Path.Combine(_dir, "config.json");
    string KeyPath => Path.Combine(_dir, "pair.key");

    public static string DefaultDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Clipa");

    public Store(string dir)
    {
        _dir = dir;
        Directory.CreateDirectory(dir);
        Load();
        if (Id.Length != Proto.IdLen)
        {
            Id = RandomNumberGenerator.GetBytes(Proto.IdLen);
            Save();
        }
        if (Name.Length == 0) Name = Environment.MachineName;
    }

    void Load()
    {
        try
        {
            if (!File.Exists(ConfigPath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(ConfigPath));
            var r = doc.RootElement;
            Id = Hex(Str(r, "id")) ?? [];
            Name = Str(r, "name") ?? "";
            PeerId = Hex(Str(r, "peer_id"));
            if (PeerId != null && PeerId.Length != Proto.IdLen) PeerId = null;
            PeerName = Str(r, "peer_name");
            LastHost = Str(r, "last_host");
            PeerHost = Str(r, "peer_host");
            Notify = !(r.TryGetProperty("notify", out var nv) && nv.ValueKind == JsonValueKind.False);
        }
        catch { /* 깨진 설정은 새로 만든다 */ }
    }

    static string? Str(JsonElement r, string name) =>
        r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    static byte[]? Hex(string? s)
    {
        if (s == null) return null;
        try { return Convert.FromHexString(s); } catch { return null; }
    }

    void Save()
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("id", Proto.Hex(Id));
            w.WriteString("name", Name.Length == 0 ? Environment.MachineName : Name);
            w.WriteString("peer_id", PeerId == null ? "" : Proto.Hex(PeerId));
            w.WriteString("peer_name", PeerName ?? "");
            w.WriteString("last_host", LastHost ?? "");
            w.WriteString("peer_host", PeerHost ?? "");
            w.WriteBoolean("notify", Notify);
            w.WriteEndObject();
        }
        string tmp = ConfigPath + ".tmp";
        File.WriteAllBytes(tmp, ms.ToArray());
        File.Move(tmp, ConfigPath, true);
    }

    public byte[]? LoadPairKey()
    {
        lock (_lock)
        {
            if (_key != null) return _key;
            try
            {
                byte[]? k = Unprotect(File.ReadAllBytes(KeyPath));
                if (k != null && k.Length == Proto.KeyLen) _key = k;
            }
            catch { }
            return _key;
        }
    }

    public void SavePairing(byte[] peerId, string peerName, byte[] key, string host)
    {
        lock (_lock)
        {
            File.WriteAllBytes(KeyPath, Protect(key));
            _key = key;
            PeerId = peerId;
            PeerName = peerName;
            LastHost = host;
            Save();
        }
    }

    public void ClearPairing()
    {
        lock (_lock)
        {
            _key = null;
            PeerId = null;
            PeerName = null;
            LastHost = null;
            try { File.Delete(KeyPath); } catch { }
            Save();
        }
    }

    public void SetNotify(bool on)
    {
        lock (_lock)
        {
            Notify = on;
            try { Save(); } catch { }
        }
    }

    public void SetLastHost(string host)
    {
        lock (_lock)
        {
            if (LastHost == host) return;
            LastHost = host;
            try { Save(); } catch { }
        }
    }

    // ── DPAPI ───────────────────────────────────────────────────────────
    struct Blob { public uint cb; public byte* pb; }

    [LibraryImport("crypt32.dll")]
    private static partial int CryptProtectData(Blob* dataIn, char* descr, void* entropy, void* reserved, void* prompt, uint flags, Blob* dataOut);

    [LibraryImport("crypt32.dll")]
    private static partial int CryptUnprotectData(Blob* dataIn, char** descr, void* entropy, void* reserved, void* prompt, uint flags, Blob* dataOut);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint h);

    const uint CRYPTPROTECT_UI_FORBIDDEN = 1;

    static byte[] Protect(byte[] data)
    {
        fixed (byte* p = data)
        {
            Blob i = new() { cb = (uint)data.Length, pb = p }, o = default;
            if (CryptProtectData(&i, null, null, null, null, CRYPTPROTECT_UI_FORBIDDEN, &o) == 0)
                throw new CryptographicException();
            byte[] r = new ReadOnlySpan<byte>(o.pb, (int)o.cb).ToArray();
            LocalFree((nint)o.pb);
            return r;
        }
    }

    static byte[]? Unprotect(byte[] data)
    {
        fixed (byte* p = data)
        {
            Blob i = new() { cb = (uint)data.Length, pb = p }, o = default;
            if (CryptUnprotectData(&i, null, null, null, null, CRYPTPROTECT_UI_FORBIDDEN, &o) == 0) return null;
            byte[] r = new ReadOnlySpan<byte>(o.pb, (int)o.cb).ToArray();
            LocalFree((nint)o.pb);
            return r;
        }
    }
}
