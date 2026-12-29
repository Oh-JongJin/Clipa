// Win32 선언. WPF/WinForms 없이 트레이·메뉴·클립보드를 직접 다룬다.
using System.Runtime.InteropServices;

namespace Clipa;

static unsafe partial class Native
{
    public const uint WM_NULL = 0, WM_DESTROY = 0x0002, WM_CLOSE = 0x0010, WM_SETTINGCHANGE = 0x001A,
        WM_TIMER = 0x0113, WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_POWERBROADCAST = 0x0218,
        WM_CLIPBOARDUPDATE = 0x031D, WM_APP = 0x8000;
    public const uint PBT_APMRESUMEAUTOMATIC = 0x12;
    public const uint CF_UNICODETEXT = 13, CF_HDROP = 15, GMEM_MOVEABLE = 2;
    public const uint MF_STRING = 0, MF_GRAYED = 1, MF_CHECKED = 8, MF_SEPARATOR = 0x800;
    public const uint TPM_RIGHTBUTTON = 0x2, TPM_NONOTIFY = 0x80, TPM_RETURNCMD = 0x100;
    public const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    public const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10, NIF_REALTIME = 0x40;
    public const uint NIIF_USER = 0x4, NIIF_NOSOUND = 0x10, NIIF_LARGE_ICON = 0x20;
    public const uint IMAGE_ICON = 1, LR_SHARED = 0x8000;
    public const uint MB_OKCANCEL = 1, MB_ICONQUESTION = 0x20, MB_ICONINFORMATION = 0x40,
        MB_SETFOREGROUND = 0x10000, MB_TOPMOST = 0x40000;
    public const int IDOK = 1, SM_CXICON = 11, SM_CXSMICON = 49, ERROR_ALREADY_EXISTS = 183;

    public struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public delegate* unmanaged<nint, uint, nuint, nint, nint> lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground;
        public char* lpszMenuName, lpszClassName;
        public nint hIconSm;
    }

    public struct MSG
    {
        public nint hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public int x, y;
    }

    public struct POINT { public int x, y; }

    public struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID, uFlags, uCallbackMessage;
        public nint hIcon;
        public fixed char szTip[128];
        public uint dwState, dwStateMask;
        public fixed char szInfo[256];
        public uint uVersion;
        public fixed char szInfoTitle[64];
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    public struct ICONINFO
    {
        public int fIcon;
        public uint xHotspot, yHotspot;
        public nint hbmMask, hbmColor;
    }

    const string U = "user32.dll", K = "kernel32.dll";

    [LibraryImport(U)] public static partial ushort RegisterClassExW(WNDCLASSEXW* wc);
    [LibraryImport(U, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateWindowExW(uint exStyle, string cls, string title, uint style,
        int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [LibraryImport(U)] public static partial nint DefWindowProcW(nint hwnd, uint msg, nuint wp, nint lp);
    [LibraryImport(U)] public static partial int GetMessageW(MSG* msg, nint hwnd, uint min, uint max);
    [LibraryImport(U)] public static partial int TranslateMessage(MSG* msg);
    [LibraryImport(U)] public static partial nint DispatchMessageW(MSG* msg);
    [LibraryImport(U)] public static partial int PostMessageW(nint hwnd, uint msg, nuint wp, nint lp);
    [LibraryImport(U)] public static partial void PostQuitMessage(int code);
    [LibraryImport(U)] public static partial int DestroyWindow(nint hwnd);
    [LibraryImport(U, StringMarshalling = StringMarshalling.Utf16)] public static partial uint RegisterWindowMessageW(string name);
    [LibraryImport(U)] public static partial nuint SetTimer(nint hwnd, nuint id, uint ms, nint proc);
    [LibraryImport(U)] public static partial int KillTimer(nint hwnd, nuint id);
    [LibraryImport(U)] public static partial int GetSystemMetrics(int index);
    [LibraryImport(U)] public static partial int SetForegroundWindow(nint hwnd);
    [LibraryImport(U)] public static partial int GetCursorPos(POINT* pt);
    [LibraryImport(U, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int MessageBoxW(nint hwnd, string text, string caption, uint type);
    [LibraryImport(U, StringMarshalling = StringMarshalling.Utf16)] public static partial nint FindWindowW(string? cls, string? title);

    // 클립보드
    [LibraryImport(U)] public static partial int AddClipboardFormatListener(nint hwnd);
    [LibraryImport(U)] public static partial int RemoveClipboardFormatListener(nint hwnd);
    [LibraryImport(U)] public static partial int OpenClipboard(nint hwnd);
    [LibraryImport(U)] public static partial int CloseClipboard();
    [LibraryImport(U)] public static partial int EmptyClipboard();
    [LibraryImport(U)] public static partial nint GetClipboardData(uint fmt);
    [LibraryImport(U)] public static partial nint SetClipboardData(uint fmt, nint mem);
    [LibraryImport(U)] public static partial int IsClipboardFormatAvailable(uint fmt);
    [LibraryImport(U)] public static partial uint GetClipboardSequenceNumber();
    [LibraryImport(U, StringMarshalling = StringMarshalling.Utf16)] public static partial uint RegisterClipboardFormatW(string name);

    // 메뉴
    [LibraryImport(U)] public static partial nint CreatePopupMenu();
    [LibraryImport(U, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int AppendMenuW(nint menu, uint flags, nuint id, string? item);
    [LibraryImport(U)] public static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint tpm);
    [LibraryImport(U)] public static partial int DestroyMenu(nint menu);

    // 아이콘
    [LibraryImport(U)] public static partial nint CreateIconIndirect(ICONINFO* info);
    [LibraryImport(U)] public static partial int DestroyIcon(nint icon);
    [LibraryImport(U)] public static partial nint LoadImageW(nint inst, nint name, uint type, int cx, int cy, uint flags);
    [LibraryImport("gdi32.dll")] public static partial nint CreateBitmap(int w, int h, uint planes, uint bpp, void* bits);
    [LibraryImport("gdi32.dll")] public static partial int DeleteObject(nint obj);
    [LibraryImport("shell32.dll")] public static partial int Shell_NotifyIconW(uint msg, NOTIFYICONDATAW* data);

    [LibraryImport(K)] public static partial nint GlobalAlloc(uint flags, nuint bytes);
    [LibraryImport(K)] public static partial nint GlobalFree(nint mem);
    [LibraryImport(K)] public static partial void* GlobalLock(nint mem);
    [LibraryImport(K)] public static partial int GlobalUnlock(nint mem);
    [LibraryImport(K)] public static partial nuint GlobalSize(nint mem);
    [LibraryImport(K, StringMarshalling = StringMarshalling.Utf16)] public static partial nint GetModuleHandleW(string? name);
    [LibraryImport(K)] public static partial ushort GetUserDefaultUILanguage();
    [LibraryImport(K, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateMutexW(nint attrs, int initialOwner, string name);
}
