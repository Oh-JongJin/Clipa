// 맥에서 실제 Clipa.app 을 띄우고, 이 PC의 가짜 상대 기기(Node)와 실제 네트워크로 주고받는지 확인한다.
//   dotnet run --project windows/Clipa.Tests -- mace2e <맥 IP> <맥의 Clipa.app 경로> <원격 실행 명령...>
//   예: ... -- mace2e 192.0.2.10 Clipa/macos/build/Clipa.app ssh me@192.0.2.10
// "원격 실행 명령"은 마지막 인자로 받은 셸 명령을 맥에서 실행하는 명령이다 (보통 ssh user@host).
// 주의: 맥 메뉴 막대에 아이콘이 뜨고, 맥의 클립보드를 몇 초간 건드린다. 끝나면 텍스트를 되돌린다.
// 임시 폴더(CLIPA_DIR)를 쓰므로 실제 페어링 설정에는 영향이 없다.
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Clipa;

static class MacE2E
{
    static int _fail;
    static string[] _remote = [];
    const string Dir = "/tmp/clipa-e2e";

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok) _fail++;
    }

    static string Sh(string command)
    {
        var psi = new ProcessStartInfo(_remote[0]) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardInput = true };
        foreach (string a in _remote.Skip(1)) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add(command);
        using Process p = Process.Start(psi)!;
        p.StandardInput.Close();
        string o = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return o.Trim();
    }

    static string Hex(string s) => Proto.Hex(Encoding.UTF8.GetBytes(s));
    static string MacClipboardHex() => Sh("LANG=en_US.UTF-8 pbpaste | xxd -p | tr -d '\\n'");
    static void MacCopy(string text) => Sh($"printf '{Hex(text)}' | xxd -r -p | LANG=en_US.UTF-8 pbcopy");

    static async Task<bool> Until(Func<bool> cond, int ms = 5000, int step = 10)
    {
        for (int t = 0; t < ms; t += step)
        {
            if (cond()) return true;
            await Task.Delay(step);
        }
        return cond();
    }

    public static async Task<int> Run(string macIp, string appPath, string[] remote)
    {
        _remote = remote;
        string dir = Path.Combine(Path.GetTempPath(), "clipa-mace2e-" + Guid.NewGuid().ToString("N"));
        var store = new Store(dir);
        byte[] key = RandomNumberGenerator.GetBytes(32), macId = RandomNumberGenerator.GetBytes(16);
        // CLIPA_E2E_DISCOVER=1 이면 주소를 모르는 상태로 시작해 비콘으로만 찾는다 (맥 앱의 탐색·로컬 네트워크 권한 확인용).
        bool discover = Environment.GetEnvironmentVariable("CLIPA_E2E_DISCOVER") == "1";
        store.SavePairing(macId, "Mac", key, discover ? $"{macIp}:1" : $"{macIp}:{Proto.Port}");

        var clips = new List<string>();
        Node Make()
        {
            var n = new Node(store, tcpPort: 0, discovery: discover);
            n.ClipReceived = t => { lock (clips) clips.Add(t); };
            n.Start();
            return n;
        }
        int Count() { lock (clips) return clips.Count; }
        string? Last() { lock (clips) return clips.Count == 0 ? null : clips[^1]; }

        Console.WriteLine($"[mac e2e] {macIp} {appPath}");
        // 맥에 "이미 이 PC와 페어링된" 임시 설정을 만들어 두고 앱을 띄운다.
        string config = $"{{\"id\":\"{Proto.Hex(macId)}\",\"name\":\"Mac E2E\",\"peer_id\":\"{Proto.Hex(store.Id)}\",\"peer_name\":\"Windows E2E\",\"notify\":false}}";   // 알림은 끈다: 테스트가 권한 창을 띄운 채 앱을 종료하면 "허용 안 함"으로 남는다
        Sh($"pkill -x Clipa; rm -rf {Dir}; mkdir -p {Dir} && chmod 700 {Dir} && printf '%s' '{config}' > {Dir}/config.json && " +
           $"printf '{Proto.Hex(key)}' | xxd -r -p > {Dir}/pair.key && chmod 600 {Dir}/pair.key && LANG=en_US.UTF-8 pbpaste > {Dir}/saved.txt; true");
        Node node = Make();
        try
        {
            Sh($"open -n --env CLIPA_DIR={Dir} '{appPath}'");
            await Task.Delay(1500);
            string pid = Sh("pgrep -x Clipa | head -1");
            Check(pid.Length > 0, $"Clipa.app is running on the Mac (pid {pid})");
            if (pid.Length == 0) return 1;
            Check(await Until(() => node.Connected, 20000), discover
                ? "Windows peer and the Mac app find each other by beacon (no address given)"
                : "Windows peer connects to the Mac app over the network");
            if (!node.Connected) return 1;
            await Task.Delay(500);

            // Windows → 맥 클립보드 (CRLF 는 맥에서 LF 가 된다)
            string t1 = "win→mac " + Guid.NewGuid().ToString("N")[..8] + " 한글 😀\r\n둘째 줄";
            int n = Count();
            node.SendClip(t1);
            string want = Hex(t1.Replace("\r\n", "\n"));
            Check(await Until(() => MacClipboardHex() == want, 6000, 50), "text from Windows lands in the Mac clipboard (CRLF → LF)");
            await Task.Delay(800);
            Check(Count() == n, "received text is not echoed back (loop guard)");

            // 맥에서 복사 → Windows
            string t2 = "mac→win " + Guid.NewGuid().ToString("N")[..8] + " 한글 😀";
            var sw = Stopwatch.StartNew();
            MacCopy(t2);
            double sshMs = sw.Elapsed.TotalMilliseconds;
            Check(await Until(() => Last() == t2, 6000), $"copy on the Mac reaches Windows ({sw.Elapsed.TotalMilliseconds - sshMs:F0} ms after the remote copy command returned)");

            // 보내면 안 되는 것들
            n = Count();
            Sh($"cat > {Dir}/conceal.swift <<'EOF'\nimport AppKit\nlet pb = NSPasteboard.general\npb.clearContents()\npb.setString(\"hunter2-secret\", forType: .string)\npb.setString(\"\", forType: NSPasteboard.PasteboardType(\"org.nspasteboard.ConcealedType\"))\nEOF\nswift {Dir}/conceal.swift");
            await Task.Delay(1000);
            Check(Sh("LANG=en_US.UTF-8 pbpaste") == "hunter2-secret" && Count() == n, "clipboard marked as concealed (password manager) is not sent");

            Sh($"cat > {Dir}/file.swift <<'EOF'\nimport AppKit\nlet pb = NSPasteboard.general\npb.clearContents()\npb.writeObjects([URL(fileURLWithPath: \"/etc/hosts\") as NSURL])\nEOF\nswift {Dir}/file.swift");
            await Task.Delay(1000);
            Check(Count() == n, "file copy (Finder style) is not sent");

            // 연달아 복사
            string t3 = "third " + Guid.NewGuid().ToString("N")[..8];
            MacCopy(t3);
            Check(await Until(() => Last() == t3, 6000) && Count() == n + 1, "normal copy after those is sent once");

            // 상대(Windows)가 사라졌다 돌아오면 다시 붙는다
            node.Dispose();
            await Task.Delay(1500);
            node = Make();
            Check(await Until(() => node.Connected, 15000), "reconnects after the Windows side restarts");
            string t4 = "after reconnect " + Guid.NewGuid().ToString("N")[..8];
            MacCopy(t4);
            Check(await Until(() => Last() == t4, 6000), "sync works after reconnect");

            // 대기 상태의 자원 사용 (ps 의 cputime 은 1/100초 단위)
            string a = Sh($"ps -o cputime=,rss= -p {pid}");
            await Task.Delay(10000);
            string b = Sh($"ps -o cputime=,rss= -p {pid}");
            Console.WriteLine($"  info mac idle 10 s: cputime {a.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]} → {b.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]}, rss {int.Parse(b.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]) / 1024.0:F1} MB");
            Console.WriteLine("  info app size " + Sh($"du -sh '{appPath}' | cut -f1"));
        }
        finally
        {
            node.Dispose();
            Sh($"pkill -x Clipa; LANG=en_US.UTF-8 pbcopy < {Dir}/saved.txt; rm -rf {Dir}; true");
            try { Directory.Delete(dir, true); } catch { }
        }
        Console.WriteLine(_fail == 0 ? "\nALL PASSED" : $"\n{_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }
}
