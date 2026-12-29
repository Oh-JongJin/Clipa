// 트레이 아이콘. 아이콘은 파일 없이 그 자리에서 그린다 (어떤 DPI에서도 선명하고, 작업 표시줄 색에 맞춘다).
using Microsoft.Win32;
using static Clipa.Native;

namespace Clipa;

enum TrayState { Searching, Connected, Paused }

static unsafe class Tray
{
    static nint _hwnd, _icon, _appIcon;
    static uint _msg;
    static TrayState _state;
    static bool _light, _added;
    static string _tip = "Clipa";

    public static void Init(nint hwnd, uint callbackMessage)
    {
        _hwnd = hwnd;
        _msg = callbackMessage;
        _light = LightTaskbar();
        _icon = MakeIcon(_state, _light);
        // 알림에 쓸 앱 아이콘 (exe 에 들어 있는 clipa.ico, 리소스 ID 32512). 없으면 아이콘 없이 뜬다.
        int size = GetSystemMetrics(SM_CXICON);
        _appIcon = LoadImageW(GetModuleHandleW(null), 32512, IMAGE_ICON, size, size, LR_SHARED);
    }

    /// <summary>처음 한 번, 그리고 탐색기가 다시 시작됐을 때(TaskbarCreated) 부른다.</summary>
    public static void Add()
    {
        NOTIFYICONDATAW d = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        _added = Shell_NotifyIconW(NIM_ADD, &d) != 0;
    }

    public static void Update(TrayState state, string tip)
    {
        bool light = LightTaskbar();
        if (state != _state || light != _light)
        {
            nint old = _icon;
            _state = state;
            _light = light;
            _icon = MakeIcon(state, light);
            _tip = tip;
            Modify(NIF_ICON | NIF_TIP);
            if (old != 0) DestroyIcon(old);
        }
        else if (tip != _tip)
        {
            _tip = tip;
            Modify(NIF_TIP);
        }
    }

    public static void ThemeMayHaveChanged() => Update(_state, _tip);

    /// <summary>quiet: 자주 뜨는 알림용. 소리 없이, 이전 알림을 지우고 띄워서 쌓이지 않게 한다.</summary>
    public static void Balloon(string title, string text, bool quiet = false)
    {
        if (quiet)
        {
            NOTIFYICONDATAW clear = Data(NIF_INFO);      // 빈 문구 = 떠 있는 알림 닫기
            Shell_NotifyIconW(NIM_MODIFY, &clear);
        }
        // NIF_REALTIME: 바로 띄울 수 없으면 나중에 뒤늦게 띄우지 말고 버린다.
        NOTIFYICONDATAW d = Data(NIF_INFO | (quiet ? NIF_REALTIME : 0));
        Copy(d.szInfoTitle, 64, title);
        Copy(d.szInfo, 256, text);
        d.dwInfoFlags = (quiet ? NIIF_NOSOUND : 0) | (_appIcon != 0 ? NIIF_USER | NIIF_LARGE_ICON : 0);
        d.hBalloonIcon = _appIcon;
        Shell_NotifyIconW(NIM_MODIFY, &d);
    }

    public static void Remove()
    {
        NOTIFYICONDATAW d = Data(0);
        Shell_NotifyIconW(NIM_DELETE, &d);
        if (_icon != 0) DestroyIcon(_icon);
    }

    static void Modify(uint flags)
    {
        NOTIFYICONDATAW d = Data(flags);
        if (!_added || Shell_NotifyIconW(NIM_MODIFY, &d) == 0) Add();
    }

    static NOTIFYICONDATAW Data(uint flags)
    {
        NOTIFYICONDATAW d = default;
        d.cbSize = (uint)sizeof(NOTIFYICONDATAW);
        d.hWnd = _hwnd;
        d.uID = 1;
        d.uFlags = flags;
        d.uCallbackMessage = _msg;
        d.hIcon = _icon;
        Copy(d.szTip, 128, _tip);
        return d;
    }

    static void Copy(char* dst, int cap, string s)
    {
        int n = Math.Min(s.Length, cap - 1);
        s.AsSpan(0, n).CopyTo(new Span<char>(dst, cap));
        dst[n] = '\0';
    }

    static bool LightTaskbar()
    {
        try
        {
            using RegistryKey? k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("SystemUsesLightTheme") is int v && v != 0;
        }
        catch { return false; }
    }

    // ── 그리기 ──────────────────────────────────────────────────────────
    // 클립보드 모양. 연결됨 = 채움, 찾는 중 = 테두리만, 일시정지 = 테두리 + 세로 막대 두 개.
    // 좌표는 0~1 단위 정사각형. tools/make_icon.py 와 같은 도형이다.

    static float RoundRect(float x, float y, float x0, float y0, float x1, float y1, float r)
    {
        float qx = MathF.Abs(x - (x0 + x1) / 2) - ((x1 - x0) / 2 - r);
        float qy = MathF.Abs(y - (y0 + y1) / 2) - ((y1 - y0) / 2 - r);
        float ox = MathF.Max(qx, 0), oy = MathF.Max(qy, 0);
        return MathF.Sqrt(ox * ox + oy * oy) + MathF.Min(MathF.Max(qx, qy), 0) - r;
    }

    static bool Inside(float x, float y, TrayState state)
    {
        float tab = RoundRect(x, y, 0.34f, 0.03f, 0.66f, 0.27f, 0.07f);
        if (tab <= 0) return true;
        if (tab <= 0.065f) return false;                       // 집게 둘레의 틈
        float body = RoundRect(x, y, 0.16f, 0.14f, 0.84f, 0.97f, 0.12f);
        if (state == TrayState.Connected) return body <= 0;
        if (body <= 0 && body >= -0.095f) return true;         // 테두리
        if (state == TrayState.Paused && y >= 0.47f && y <= 0.77f)
            return (x >= 0.35f && x <= 0.45f) || (x >= 0.55f && x <= 0.65f);
        return false;
    }

    static nint MakeIcon(TrayState state, bool light)
    {
        int size = Math.Max(16, GetSystemMetrics(SM_CXSMICON));
        byte c = light ? (byte)0x1F : (byte)0xFF;
        const int SS = 4;                                      // 4×4 슈퍼샘플링
        uint[] px = new uint[size * size];
        for (int py = 0; py < size; py++)
        for (int pxi = 0; pxi < size; pxi++)
        {
            int hit = 0;
            for (int sy = 0; sy < SS; sy++)
            for (int sx = 0; sx < SS; sx++)
                if (Inside((pxi + (sx + 0.5f) / SS) / size, (py + (sy + 0.5f) / SS) / size, state)) hit++;
            uint a = (uint)(hit * 255 / (SS * SS));
            px[py * size + pxi] = a << 24 | (uint)c << 16 | (uint)c << 8 | c;
        }

        nint color, mask;
        fixed (uint* p = px) color = CreateBitmap(size, size, 1, 32, p);
        mask = CreateBitmap(size, size, 1, 1, null);
        ICONINFO info = new() { fIcon = 1, hbmColor = color, hbmMask = mask };
        nint icon = CreateIconIndirect(&info);
        DeleteObject(color);
        DeleteObject(mask);
        return icon;
    }
}
