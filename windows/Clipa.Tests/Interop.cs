// 실제 네트워크를 거쳐 macOS 구현과 통하는지 확인한다.
//   맥:      cd macos && ./test.sh serve            (포트 41500 에서 대기, 받은 텍스트를 "echo:" 를 붙여 되돌려 준다)
//   Windows: dotnet run --project windows/Clipa.Tests -- interop <맥 IP>[:포트]
// 주소 없이 비콘으로 서로를 찾는 변형 (실제 앱은 끄고 돌린다 — UDP 41414 를 같이 쓴다):
//   맥:      ./test.sh serve 41500 discover
//   Windows: dotnet run --project windows/Clipa.Tests -- interop discover
// 양쪽 모두 임시 폴더를 쓰므로 실제 Clipa 의 페어링에는 영향이 없다. 확인 숫자는 자동으로 수락한다(테스트 전용).
using System.Diagnostics;
using System.Net;
using Clipa;

static class Interop
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok) _fail++;
    }

    static async Task<bool> Until(Func<bool> cond, int ms = 5000)
    {
        for (int t = 0; t < ms; t += 2)
        {
            if (cond()) return true;
            await Task.Delay(2);
        }
        return cond();
    }

    public static async Task<int> Run(string target)
    {
        bool discover = target == "discover";
        int port = 41500;
        int colon = target.LastIndexOf(':');
        if (colon > 0 && int.TryParse(target.AsSpan(colon + 1), out int p)) { port = p; target = target[..colon]; }
        IPEndPoint? ep = discover ? null : new IPEndPoint(IPAddress.Parse(target), port);

        string dir = Path.Combine(Path.GetTempPath(), "clipa-interop-" + Guid.NewGuid().ToString("N"));
        var store = new Store(dir);
        var clips = new List<string>();
        string? code = null, peer = null;

        Node Make()
        {
            var n = new Node(store, tcpPort: 0, discovery: discover);
            n.ClipReceived = t => { lock (clips) clips.Add(t); };
            n.PairingPrompt = (tok, name, c) => { peer = name; code = c; n.ConfirmPairing(tok, true); };
            n.Start();
            return n;
        }
        string? Last() { lock (clips) return clips.Count == 0 ? null : clips[^1]; }

        async Task Echo(Node n, string text, string what)
        {
            var sw = Stopwatch.StartNew();
            n.SendClip(text);
            bool ok = await Until(() => Last() == "echo:" + text, 8000);
            Check(ok, $"{what} ({sw.Elapsed.TotalMilliseconds:F1} ms round trip)");
        }

        Console.WriteLine($"[interop] {(discover ? "discovery (no address given)" : ep!.ToString())}");
        Node node = Make();
        try
        {
            var found = Stopwatch.StartNew();
            node.EnterPairingMode();
            if (ep != null) _ = node.DialPair(ep);
            Check(await Until(() => node.Connected, 25000), $"paired with '{peer}' over the network, code {code} ({found.Elapsed.TotalSeconds:F1} s)");
            if (!node.Connected) return 1;

            await Echo(node, "hello from windows", "plain text");
            await Echo(node, "한글 텍스트와 이모지 😀\r\n둘째 줄\t탭", "Korean, emoji, CRLF, tab");
            await Echo(node, new string('가', (Proto.MaxText - 8) / 3), "about 1 MiB");
            for (int i = 0; i < 5; i++) await Echo(node, "ping " + i, "small text #" + i);

            // 재시작 후 저장된 키로 재연결 (페어링 없이)
            node.Dispose();
            await Task.Delay(500);
            node = Make();
            code = null;
            if (ep != null) _ = node.DialSession(ep);       // 탐색 모드에서는 저장된 주소·비콘으로 스스로 붙는다
            Check(await Until(() => node.Connected, 15000) && code == null, "reconnect with the stored key, no pairing");
            await Echo(node, "after reconnect", "text after reconnect");

            node.SendClip("quit");      // 맥 쪽 테스트 서버를 끝낸다
            await Task.Delay(300);
        }
        finally
        {
            node.Dispose();
            try { Directory.Delete(dir, true); } catch { }
        }
        Console.WriteLine(_fail == 0 ? "\nALL PASSED" : $"\n{_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }
}
