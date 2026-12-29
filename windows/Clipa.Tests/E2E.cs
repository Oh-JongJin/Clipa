// 실제 Clipa.exe 를 띄우고, 같은 PC에서 "가짜 상대 기기"(Node)와 주고받는지 확인한다.
// 주의: 실행 중 몇 초간 실제 클립보드를 건드리고 트레이 메뉴를 한 번 연다. 끝나면 텍스트를 되돌린다.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Clipa;
using static Clipa.Native;

static partial class E2E
{
    [LibraryImport("user32.dll")] private static unsafe partial int GetWindowRect(nint hwnd, int* rect);
    [LibraryImport("user32.dll")] private static partial int IsWindowVisible(nint hwnd);
    [LibraryImport("user32.dll")] private static partial int SetProcessDpiAwarenessContext(nint ctx);

    static int _fail;
    static nint _hwnd;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok) _fail++;
    }

    static async Task<bool> Until(Func<bool> cond, int ms = 3000)
    {
        for (int t = 0; t < ms; t += 5)
        {
            if (cond()) return true;
            await Task.Delay(5);
        }
        return cond();
    }

    static unsafe void Pump(ManualResetEventSlim ready)
    {
        _hwnd = CreateWindowExW(0, "STATIC", "ClipaE2E", 0, 0, 0, 0, 0, -3 /* HWND_MESSAGE */, 0, 0, 0);
        ready.Set();
        MSG msg;
        while (GetMessageW(&msg, 0, 0, 0) > 0) DispatchMessageW(&msg);
    }

    /// <summary>사용자가 복사한 것처럼 클립보드에 쓴다. extraFormat 은 비밀번호 관리자 표식 흉내용.</summary>
    static unsafe void Copy(string text, string? extraFormat = null)
    {
        for (int i = 0; i < 20 && OpenClipboard(_hwnd) == 0; i++) Thread.Sleep(10);
        EmptyClipboard();
        nint mem = GlobalAlloc(GMEM_MOVEABLE, (nuint)(text.Length + 1) * 2);
        char* p = (char*)GlobalLock(mem);
        text.AsSpan().CopyTo(new Span<char>(p, text.Length));
        p[text.Length] = '\0';
        GlobalUnlock(mem);
        SetClipboardData(CF_UNICODETEXT, mem);
        if (extraFormat != null) SetClipboardData(RegisterClipboardFormatW(extraFormat), GlobalAlloc(GMEM_MOVEABLE, 1));
        CloseClipboard();
    }

    static unsafe string? Paste()
    {
        for (int i = 0; i < 20 && OpenClipboard(_hwnd) == 0; i++) Thread.Sleep(10);
        try
        {
            nint h = GetClipboardData(CF_UNICODETEXT);
            if (h == 0) return null;
            char* p = (char*)GlobalLock(h);
            string s = new(p);
            GlobalUnlock(h);
            return s;
        }
        finally { CloseClipboard(); }
    }

    sealed class Fake : IDisposable
    {
        public readonly Node Node;
        public readonly List<string> Clips = [];
        public Fake(Store store)
        {
            Node = new Node(store, tcpPort: 0, discovery: false);
            Node.ClipReceived = t => { lock (Clips) Clips.Add(t); };
            Node.Start();
        }
        public int Count { get { lock (Clips) return Clips.Count; } }
        public string? Last { get { lock (Clips) return Clips.Count == 0 ? null : Clips[^1]; } }
        public void Dispose() => Node.Dispose();
    }

    public static async Task<int> Run(string exe, string? menuPng, string? toastPng = null)
    {
        exe = Path.GetFullPath(exe);
        SetProcessDpiAwarenessContext(-4);   // 메뉴 캡처 좌표가 실제 픽셀과 맞도록
        string appDir = Path.Combine(Path.GetTempPath(), "clipa-e2e-app-" + Guid.NewGuid().ToString("N"));
        string fakeDir = Path.Combine(Path.GetTempPath(), "clipa-e2e-fake-" + Guid.NewGuid().ToString("N"));
        // 클립보드 소유자 창은 메시지를 처리해야 한다. 그렇지 않으면 다른 프로그램이 클립보드를 비울 때
        // 보내는 WM_DESTROYCLIPBOARD 에 응답하지 못해 그 프로그램을 몇 초씩 붙잡는다.
        var ready = new ManualResetEventSlim();
        new Thread(() => Pump(ready)) { IsBackground = true }.Start();
        ready.Wait();
        string? saved = Paste();
        Process? app = null;
        try
        {
            // 두 기기가 이미 페어링된 상태를 만들어 둔다 (페어링 대화상자는 Tests.cs 의 Node 테스트가 다룬다).
            var appStore = new Store(appDir);
            var fakeStore = new Store(fakeDir);
            byte[] key = RandomNumberGenerator.GetBytes(32);
            fakeStore.SavePairing(appStore.Id, "App", key, "127.0.0.1:" + Proto.Port);
            var fake = new Fake(fakeStore);
            appStore.SavePairing(fakeStore.Id, "가짜 MacBook", key, "127.0.0.1:" + fake.Node.TcpPort);

            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            psi.Environment["CLIPA_DIR"] = appDir;
            var sw = Stopwatch.StartNew();
            app = Process.Start(psi)!;
            Console.WriteLine("[e2e] " + exe);
            Check(await Until(() => fake.Node.Connected, 8000), $"app starts and connects by itself ({sw.ElapsedMilliseconds} ms after launch)");
            await Task.Delay(300);

            // Windows 에서 복사 → 상대가 받는다
            string t1 = "win→mac " + Guid.NewGuid().ToString("N")[..8] + " 한글 😀";
            sw.Restart();
            Copy(t1);
            Check(await Until(() => fake.Last == t1), $"copy on Windows reaches the peer ({sw.Elapsed.TotalMilliseconds:F1} ms)");

            // 상대가 보냄 → Windows 클립보드에 들어간다, 그리고 되돌아가지 않는다
            string t2 = "mac→win " + Guid.NewGuid().ToString("N")[..8] + "\r\n둘째 줄";
            int n = fake.Count;
            sw.Restart();
            fake.Node.SendClip(t2);
            Check(await Until(() => Paste() == t2), $"text from the peer lands in the Windows clipboard ({sw.Elapsed.TotalMilliseconds:F1} ms)");
            if (toastPng != null)
            {
                // 수신 알림: 알림 창 영역만 찍어 둔다 (문구와 모양을 눈으로 확인하는 용도. 방해 금지 모드면 안 뜬다).
                nint toast = 0;
                await Until(() => (toast = FindToast()) != 0, 4000);
                if (toast != 0) { await Task.Delay(600); Capture(toast, toastPng); }
                Console.WriteLine("  info receive notification " + (toast != 0 ? "shown" : "not found on screen"));
            }
            await Task.Delay(700);
            Check(fake.Count == n, "received text is not echoed back (loop guard)");
            if (fake.Count != n)
                lock (fake.Clips)
                    foreach (string c in fake.Clips.Skip(n))
                        Console.WriteLine($"       echoed: {(c == t2 ? "the same text" : c == t1 ? "the earlier text" : "other text, " + c.Length + " chars")}");

            // 같은 텍스트를 연달아 두 번 쓰는 앱
            string t3 = "dup " + Guid.NewGuid().ToString("N")[..8];
            n = fake.Count;
            Copy(t3); Copy(t3);
            await Until(() => fake.Last == t3);
            await Task.Delay(400);
            Check(fake.Count == n + 1, "double write of one copy is sent once");

            // 비밀번호 관리자 표식
            n = fake.Count;
            Copy("hunter2-secret", "ExcludeClipboardContentFromMonitorProcessing");
            await Task.Delay(500);
            Check(fake.Count == n, "clipboard marked as sensitive is not sent");

            // 1 MiB 초과
            Copy(new string('x', Proto.MaxText + 1));
            await Task.Delay(500);
            Check(fake.Count == n, "text over 1 MiB is not sent");
            Copy(new string('y', Proto.MaxText));
            Check(await Until(() => fake.Count == n + 1 && fake.Last!.Length == Proto.MaxText, 5000), "text of exactly 1 MiB is sent");

            // 히스토리 메뉴: 최근 5개만, 숫자 키로 선택
            string[] h = new string[7];
            for (int i = 0; i < 7; i++)
            {
                h[i] = i == 5 ? "https://example.com/a?b=1&c=2  줄바꿈과\r\n\t탭이 있는 아주 긴 텍스트는 메뉴에서 한 줄로 잘려야 한다 " + i : "history item " + i;
                Copy(h[i]);
                await Until(() => fake.Last == h[i]);
            }
            nint appWnd = FindWindowW("ClipaWindow", null);
            Check(appWnd != 0, "app window found");
            PostMessageW(appWnd, WM_APP + 1, 0, (nint)WM_LBUTTONUP);     // 트레이 아이콘 클릭과 같은 메시지
            nint menu = 0;
            await Until(() => (menu = FindWindowW("#32768", null)) != 0 && IsWindowVisible(menu) != 0, 3000);
            Check(menu != 0, "tray menu opens");
            if (menu != 0)
            {
                await Task.Delay(300);
                if (menuPng != null) Capture(menu, menuPng);
                n = fake.Count;
                PostMessageW(menu, 0x0100 /* WM_KEYDOWN */, '3', 0);     // 숫자 3 = 세 번째 최근 항목 = h[4]
                bool picked = await Until(() => Paste() == h[4], 2000);
                Check(picked, "pressing 3 in the menu puts the 3rd recent item on the clipboard");
                Check(await Until(() => fake.Last == h[4] && fake.Count == n + 1), "picked history item is sent to the peer");
                if (!picked) PostMessageW(appWnd, 0x001F /* WM_CANCELMODE */, 0, 0);
            }

            // 상대가 사라졌다 돌아오면 스스로 다시 붙는다
            int port = fake.Node.TcpPort;
            fake.Dispose();
            await Task.Delay(1500);
            fake = new Fake(fakeStore);
            _ = fake.Node.DialSession(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, Proto.Port));
            Check(await Until(() => fake.Node.Connected, 8000), "reconnects after the peer restarts");
            string t4 = "after reconnect " + Guid.NewGuid().ToString("N")[..8];
            Copy(t4);
            Check(await Until(() => fake.Last == t4), "sync works after reconnect");

            // 대기 상태의 자원 사용
            app.Refresh();
            TimeSpan cpu0 = app.TotalProcessorTime;
            await Task.Delay(5000);
            app.Refresh();
            double cpuMs = (app.TotalProcessorTime - cpu0).TotalMilliseconds;
            Console.WriteLine($"  info idle 5 s: CPU {cpuMs:F0} ms, private memory {app.PrivateMemorySize64 / 1048576.0:F1} MB, working set {app.WorkingSet64 / 1048576.0:F1} MB, threads {app.Threads.Count}");
            Console.WriteLine($"  info exe size {new FileInfo(exe).Length / 1048576.0:F2} MB");
            Check(cpuMs < 100, "idle CPU is near zero");

            // 정상 종료 (WM_CLOSE → 트레이 아이콘 제거)
            PostMessageW(appWnd, WM_CLOSE, 0, 0);
            Check(app.WaitForExit(3000), "app exits cleanly on close");
            fake.Dispose();
        }
        finally
        {
            try { if (app is { HasExited: false }) app.Kill(); } catch { }
            if (saved != null) Copy(saved);
            try { Directory.Delete(appDir, true); Directory.Delete(fakeDir, true); } catch { }
        }
        Console.WriteLine(_fail == 0 ? "\nALL PASSED" : $"\n{_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static nint FindToast()
    {
        foreach (string title in new[] { "새 알림", "New notification" })
        {
            nint h = FindWindowW("Windows.UI.Core.CoreWindow", title);
            if (h != 0 && IsWindowVisible(h) != 0) return h;
        }
        return 0;
    }

    /// <summary>메뉴 창 영역만 PNG로 저장한다 (화면의 다른 부분은 찍지 않는다).</summary>
    static unsafe void Capture(nint hwnd, string path)
    {
        int* r = stackalloc int[4];
        GetWindowRect(hwnd, r);
        int w = r[2] - r[0], hgt = r[3] - r[1];
        string ps = "Add-Type -AssemblyName System.Drawing; " +
            $"$b = New-Object System.Drawing.Bitmap({w},{hgt}); $g = [System.Drawing.Graphics]::FromImage($b); " +
            $"$g.CopyFromScreen({r[0]},{r[1]},0,0,$b.Size); $b.Save('{Path.GetFullPath(path).Replace("'", "''")}'); $g.Dispose(); $b.Dispose()";
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(ps);
        using Process p = Process.Start(psi)!;
        p.WaitForExit(15000);
    }
}
