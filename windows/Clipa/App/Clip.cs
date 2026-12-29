// 클립보드 읽기/쓰기 — DESIGN.md 4장.
using static Clipa.Native;

namespace Clipa;

static unsafe class Clip
{
    public enum Result { Busy, Skip, Text }

    static nint _hwnd;
    static uint _marker, _exclude, _canHistory, _canCloud;

    public static void Init(nint hwnd)
    {
        _hwnd = hwnd;
        _marker = RegisterClipboardFormatW("Clipa.Remote");
        // 비밀번호 관리자 등이 "기록·동기화하지 말라"는 뜻으로 붙이는 형식들
        _exclude = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
        _canHistory = RegisterClipboardFormatW("CanIncludeInClipboardHistory");
        _canCloud = RegisterClipboardFormatW("CanUploadToCloudClipboard");
        AddClipboardFormatListener(hwnd);
    }

    /// <summary>보낼 텍스트가 있으면 Text. 보내면 안 되는 내용이면 Skip. 다른 앱이 잡고 있으면 Busy.</summary>
    public static Result TryRead(out string text)
    {
        text = "";
        if (OpenClipboard(_hwnd) == 0) return Result.Busy;
        try
        {
            if (IsClipboardFormatAvailable(_marker) != 0) return Result.Skip;      // 내가 받아서 쓴 것
            if (IsClipboardFormatAvailable(_exclude) != 0) return Result.Skip;     // 민감 표식
            if (IsZero(_canHistory) || IsZero(_canCloud)) return Result.Skip;
            if (IsClipboardFormatAvailable(CF_HDROP) != 0) return Result.Skip;     // 파일 복사
            string? t = ReadText(Proto.MaxText);
            if (t == null) return Result.Skip;
            text = t;
            return Result.Text;
        }
        finally { CloseClipboard(); }
    }

    /// <summary>현재 클립보드 텍스트가 주어진 텍스트와 같은가 (표식·제외 규칙과 무관).</summary>
    public static bool CurrentTextEquals(string text)
    {
        if (OpenClipboard(_hwnd) == 0) return false;
        try { return ReadText(text.Length) == text; }
        finally { CloseClipboard(); }
    }

    /// <summary>mark=true 면 Clipa 표식을 같이 써서 다시 감지됐을 때 무시되게 한다.</summary>
    public static bool Write(string text, bool mark)
    {
        bool open = false;
        for (int i = 0; i < 10 && !(open = OpenClipboard(_hwnd) != 0); i++) Thread.Sleep(10);
        if (!open) return false;
        try
        {
            EmptyClipboard();
            nuint bytes = (nuint)(text.Length + 1) * 2;
            nint mem = GlobalAlloc(GMEM_MOVEABLE, bytes);
            if (mem == 0) return false;
            char* p = (char*)GlobalLock(mem);
            text.AsSpan().CopyTo(new Span<char>(p, text.Length));
            p[text.Length] = '\0';
            GlobalUnlock(mem);
            if (SetClipboardData(CF_UNICODETEXT, mem) == 0) { GlobalFree(mem); return false; }

            if (mark)
            {
                nint m = GlobalAlloc(GMEM_MOVEABLE, 1);
                if (m != 0 && SetClipboardData(_marker, m) == 0) GlobalFree(m);
            }
            return true;
        }
        finally { CloseClipboard(); }
    }

    // 클립보드가 열린 상태에서만 부른다. maxChars 를 넘는 텍스트는 복사하지 않고 null.
    static string? ReadText(int maxChars)
    {
        if (IsClipboardFormatAvailable(CF_UNICODETEXT) == 0) return null;
        nint h = GetClipboardData(CF_UNICODETEXT);
        if (h == 0) return null;
        char* p = (char*)GlobalLock(h);
        if (p == null) return null;
        try
        {
            nuint cap = GlobalSize(h) / 2;
            int n = 0;
            while ((nuint)n < cap && p[n] != '\0')
            {
                if (++n > maxChars) return null;
            }
            return new string(p, 0, n);
        }
        finally { GlobalUnlock(h); }
    }

    static bool IsZero(uint fmt)
    {
        if (IsClipboardFormatAvailable(fmt) == 0) return false;
        nint h = GetClipboardData(fmt);
        if (h == 0) return false;
        int* p = (int*)GlobalLock(h);
        if (p == null) return false;
        try { return GlobalSize(h) >= 4 && *p == 0; }
        finally { GlobalUnlock(h); }
    }
}
