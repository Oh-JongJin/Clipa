// 진입점. 숨은 창 하나가 트레이·클립보드·네트워크 이벤트를 모두 받는다.
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using static Clipa.Native;

namespace Clipa;

static unsafe class App
{
    const uint WM_TRAY = WM_APP + 1, WM_NODE = WM_APP + 2;
    const nuint TimerClip = 1;
    const int HistoryMax = 5;
    const nuint IdPause = 1, IdPair = 2, IdUnpair = 3, IdAutoStart = 4, IdQuit = 5, IdNotify = 6, IdHistory = 100;

    static nint _hwnd;
    static uint _taskbarCreated;
    static Node _node = null!;
    static Store _store = null!;
    static readonly ConcurrentQueue<Action> _queue = new();
    static readonly List<string> _history = [];      // 최신이 앞. 메모리에만 둔다.
    static bool _paused;

    // 클립보드 감지 상태
    static uint _lastSeq;
    static string? _lastSent;
    static long _lastSentAt;
    static int _retries;

    static int Main()
    {
        CreateMutexW(0, 0, "Local\\Clipa.SingleInstance");
        if (Marshal.GetLastPInvokeError() == ERROR_ALREADY_EXISTS) return 0;

        nint inst = GetModuleHandleW(null);
        fixed (char* cls = "ClipaWindow")
        {
            WNDCLASSEXW wc = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WndProc,
                hInstance = inst,
                lpszClassName = cls,
            };
            RegisterClassExW(&wc);
        }
        // 화면에 보이지 않는 일반 창. (메시지 전용 창은 TaskbarCreated 같은 브로드캐스트를 못 받는다.)
        _hwnd = CreateWindowExW(0, "ClipaWindow", "Clipa", 0, 0, 0, 0, 0, 0, 0, inst, 0);
        if (_hwnd == 0) return 1;
        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");

        // CLIPA_DIR: 설정 폴더를 바꿔 실행 (테스트용)
        _store = new Store(Environment.GetEnvironmentVariable("CLIPA_DIR") is { Length: > 0 } dir ? dir : Store.DefaultDir);
        _node = new Node(_store);
        _node.ClipReceived = text => Post(() => OnClipReceived(text));
        _node.StateChanged = () => Post(UpdateTray);
        _node.PairingPrompt = (token, peer, code) => Post(() => ShowPairDialog(token, peer, code));
        _node.PairingEnded = (token, ok) => Post(() => OnPairingEnded(ok));
        _node.PairingModeExpired = () => Post(() => Tray.Balloon("Clipa", L.PairTimeout));

        Tray.Init(_hwnd, WM_TRAY);
        Tray.Add();
        UpdateTray();
        _lastSeq = GetClipboardSequenceNumber();   // 시작 전에 있던 내용은 보내지 않는다
        Clip.Init(_hwnd);
        _node.Start();
        if (!_node.Paired) Tray.Balloon("Clipa", L.FirstRun);

        MSG msg;
        while (GetMessageW(&msg, 0, 0, 0) > 0)
        {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }

        RemoveClipboardFormatListener(_hwnd);
        Tray.Remove();
        _node.Dispose();
        return 0;
    }

    /// <summary>네트워크 스레드 → UI 스레드.</summary>
    static void Post(Action a)
    {
        _queue.Enqueue(a);
        PostMessageW(_hwnd, WM_NODE, 0, 0);
    }

    [UnmanagedCallersOnly]
    static nint WndProc(nint hwnd, uint msg, nuint wp, nint lp)
    {
        try
        {
            switch (msg)
            {
                case WM_CLIPBOARDUPDATE:
                    _retries = 0;
                    ReadAndSend();
                    return 0;
                case WM_TIMER when wp == TimerClip:
                    KillTimer(hwnd, TimerClip);
                    ReadAndSend();
                    return 0;
                case WM_NODE:
                    while (_queue.TryDequeue(out Action? a)) a();
                    return 0;
                case WM_TRAY:
                    uint ev = (uint)(lp & 0xFFFF);
                    if (ev is WM_LBUTTONUP or WM_RBUTTONUP) ShowMenu();
                    return 0;
                case WM_POWERBROADCAST:
                    if (wp == PBT_APMRESUMEAUTOMATIC) _node.Kick();
                    return 1;
                case WM_SETTINGCHANGE:
                    Tray.ThemeMayHaveChanged();
                    break;
                case WM_DESTROY:
                    PostQuitMessage(0);
                    return 0;
                default:
                    if (msg == _taskbarCreated && msg != 0) { Tray.Add(); return 0; }
                    break;
            }
        }
        catch { /* 창 프로시저 밖으로 예외가 나가면 프로세스가 죽는다 */ }
        return DefWindowProcW(hwnd, msg, wp, lp);
    }

    // ── 클립보드 → 네트워크 ─────────────────────────────────────────────
    static void ReadAndSend()
    {
        uint seq = GetClipboardSequenceNumber();
        if (seq == _lastSeq) return;                 // 같은 변경에 대한 중복 알림

        Clip.Result r = Clip.TryRead(out string text);
        if (r == Clip.Result.Busy)
        {
            // 복사한 앱이 아직 클립보드를 잡고 있다. 10ms 뒤에 다시.
            if (++_retries <= 10) SetTimer(_hwnd, TimerClip, 10, 0);
            return;
        }
        _lastSeq = seq;
        if (r == Clip.Result.Skip || text.Length == 0) return;

        long now = Environment.TickCount64;
        if (text == _lastSent && now - _lastSentAt < 500) return;   // 한 번의 복사를 두 번 쓰는 앱
        if (Encoding.UTF8.GetByteCount(text) > Proto.MaxText) return;
        _lastSent = text;
        _lastSentAt = now;

        Remember(text);
        if (!_paused) _node.SendClip(text);
    }

    // ── 네트워크 → 클립보드 ─────────────────────────────────────────────
    static void OnClipReceived(string text)
    {
        if (_paused || text.Length == 0) return;
        Remember(text);
        if (Clip.CurrentTextEquals(text)) return;
        Clip.Write(text, mark: true);

        if (_store.Notify)
        {
            string preview = Preview(text, forMenu: false);
            if (preview.Length > 0) Tray.Balloon(L.CopiedOn(_node.PeerName ?? "?"), preview, quiet: true);
        }
    }

    static void Remember(string text)
    {
        _history.Remove(text);
        _history.Insert(0, text);
        if (_history.Count > HistoryMax) _history.RemoveAt(HistoryMax);
    }

    // ── 트레이 ──────────────────────────────────────────────────────────
    static string StatusText()
    {
        string s = _node.Connected ? L.Connected(_node.PeerName ?? "?")
            : _node.PairingMode ? L.PairingMode
            : _node.Paired ? L.Searching(_node.PeerName ?? "?")
            : L.NoDevice;
        return _paused ? s + L.PausedSuffix : s;
    }

    static void UpdateTray()
    {
        TrayState st = _paused ? TrayState.Paused : _node.Connected ? TrayState.Connected : TrayState.Searching;
        Tray.Update(st, "Clipa — " + StatusText());
    }

    static string Label(int index, string text) => $"&{index + 1}   {Preview(text, forMenu: true)}";

    /// <summary>텍스트를 한 줄 미리보기로: 공백을 정리하고 40자에서 자른다. 히스토리 메뉴와 알림이 같이 쓴다.</summary>
    static string Preview(string text, bool forMenu)
    {
        var sb = new StringBuilder(64);
        int shown = 0;
        bool space = false;
        foreach (char ch in text.AsSpan(0, Math.Min(text.Length, 400)))
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch)) { space = shown > 0; continue; }
            if (shown >= 40) { sb.Append('…'); return sb.ToString(); }
            if (space) { sb.Append(' '); space = false; shown++; }
            if (ch == '&' && forMenu) sb.Append('&');   // 메뉴에서 &는 단축키 표시라 두 번 써야 보인다
            sb.Append(ch);
            shown++;
        }
        if (text.Length > 400) sb.Append('…');
        return sb.ToString();
    }

    static void ShowMenu()
    {
        nint menu = CreatePopupMenu();
        bool connected = _node.Connected;
        AppendMenuW(menu, MF_STRING | MF_GRAYED, 0, (connected ? "● " : "○ ") + StatusText());
        AppendMenuW(menu, MF_SEPARATOR, 0, null);

        string[] items = [.. _history];
        for (int i = 0; i < items.Length; i++) AppendMenuW(menu, MF_STRING, IdHistory + (nuint)i, Label(i, items[i]));
        if (items.Length > 0) AppendMenuW(menu, MF_SEPARATOR, 0, null);

        AppendMenuW(menu, MF_STRING | (_paused ? MF_CHECKED : 0), IdPause, L.Pause);
        AppendMenuW(menu, MF_STRING | (_store.Notify ? MF_CHECKED : 0), IdNotify, L.Notify);
        AppendMenuW(menu, MF_STRING, IdPair, _node.PairingMode ? L.PairCancel : L.Pair);
        string? peer = _node.Paired ? _node.PeerName ?? "?" : null;
        if (peer != null) AppendMenuW(menu, MF_STRING, IdUnpair, L.Unpair(peer));
        AppendMenuW(menu, MF_SEPARATOR, 0, null);
        AppendMenuW(menu, MF_STRING | (AutoStart ? MF_CHECKED : 0), IdAutoStart, L.AutoStart);
        AppendMenuW(menu, MF_STRING, IdQuit, L.Quit);

        POINT pt;
        GetCursorPos(&pt);
        SetForegroundWindow(_hwnd);                  // 없으면 메뉴 밖을 눌러도 메뉴가 안 닫힌다
        nuint cmd = (nuint)TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_NONOTIFY | TPM_RIGHTBUTTON, pt.x, pt.y, _hwnd, 0);
        PostMessageW(_hwnd, WM_NULL, 0, 0);
        DestroyMenu(menu);

        switch (cmd)
        {
            case IdPause:
                _paused = !_paused;
                UpdateTray();
                break;
            case IdNotify:
                _store.SetNotify(!_store.Notify);
                break;
            case IdPair:
                if (_node.PairingMode) _node.CancelPairingMode();
                else
                {
                    _node.EnterPairingMode();
                    Tray.Balloon("Clipa", L.PairModeHint);
                }
                break;
            case IdUnpair:
                if (peer != null && MessageBoxW(0, L.UnpairConfirm(peer), "Clipa",
                        MB_OKCANCEL | MB_ICONQUESTION | MB_SETFOREGROUND | MB_TOPMOST) == IDOK)
                    _node.Unpair();
                break;
            case IdAutoStart:
                AutoStart = !AutoStart;
                break;
            case IdQuit:
                DestroyWindow(_hwnd);
                break;
            case >= IdHistory when cmd - IdHistory < (nuint)items.Length:
                // 표식 없이 쓴다 → 일반 복사처럼 감지되어 상대에게도 전송된다.
                Clip.Write(items[(int)(cmd - IdHistory)], mark: false);
                break;
        }
    }

    // ── 페어링 ──────────────────────────────────────────────────────────
    static void ShowPairDialog(object token, string peer, string code)
    {
        string text = L.PairText(peer, code[..3] + " " + code[3..]);
        // MessageBox 는 닫힐 때까지 돌아오지 않으므로 별도 스레드에서 띄운다.
        new Thread(() =>
        {
            int r = MessageBoxW(0, text, L.PairTitle, MB_OKCANCEL | MB_ICONINFORMATION | MB_SETFOREGROUND | MB_TOPMOST);
            _node.ConfirmPairing(token, r == IDOK);
        }) { IsBackground = true }.Start();
    }

    static void OnPairingEnded(bool ok)
    {
        // 상대가 취소했거나 시간이 지났는데 대화상자가 아직 떠 있으면 닫는다.
        nint dlg = FindWindowW("#32770", L.PairTitle);
        if (dlg != 0) PostMessageW(dlg, WM_CLOSE, 0, 0);
        Tray.Balloon("Clipa", ok ? L.PairDone(_node.PeerName ?? "?") : L.PairFailed);
        UpdateTray();
    }

    // ── 자동 시작 ───────────────────────────────────────────────────────
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static bool AutoStart
    {
        get
        {
            try
            {
                using RegistryKey? k = Registry.CurrentUser.OpenSubKey(RunKey);
                return k?.GetValue("Clipa") is string s
                    && s.Trim('"').Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
        set
        {
            try
            {
                using RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value) k.SetValue("Clipa", $"\"{Environment.ProcessPath}\"");
                else k.DeleteValue("Clipa", false);
            }
            catch { }
        }
    }
}
