// 화면 문구. 시스템 언어가 한국어면 한국어, 아니면 영어.
namespace Clipa;

static class L
{
    // CLIPA_LANG=en|ko 로 바꿔 실행할 수 있다 (스크린샷·테스트용).
    static readonly bool Ko = Environment.GetEnvironmentVariable("CLIPA_LANG") switch
    {
        "ko" => true,
        "en" => false,
        _ => (Native.GetUserDefaultUILanguage() & 0x3FF) == 0x12,
    };

    public static string Connected(string peer) => Ko ? $"{peer} 연결됨" : $"Connected to {peer}";
    public static string Searching(string peer) => Ko ? $"{peer} 찾는 중…" : $"Looking for {peer}…";
    public static string PairingMode => Ko ? "연결할 기기 찾는 중…" : "Looking for a device to pair…";
    public static string NoDevice => Ko ? "연결된 기기 없음" : "No device paired";
    public static string PausedSuffix => Ko ? " (일시정지)" : " (paused)";

    public static string Pause => Ko ? "동기화 일시정지" : "Pause sync";
    public static string Notify => Ko ? "받을 때 알림" : "Notify on receive";
    public static string CopiedOn(string peer) => Ko ? $"{peer}에서 복사됨" : $"Copied on {peer}";
    public static string Pair => Ko ? "새 기기 연결" : "Pair new device";
    public static string PairCancel => Ko ? "새 기기 연결 취소" : "Cancel pairing";
    public static string Unpair(string peer) => Ko ? $"{peer} 연결 해제" : $"Unpair {peer}";
    public static string AutoStart => Ko ? "로그인 시 자동 시작" : "Start at login";
    public static string Quit => Ko ? "종료" : "Quit";

    public static string PairTitle => Ko ? "Clipa 페어링" : "Clipa Pairing";
    public static string PairText(string peer, string code) => Ko
        ? $"{peer}과(와) 연결합니다.\n\n        {code}\n\n두 기기에 같은 숫자가 보이면 [확인]을 누르세요.\n숫자가 다르면 [취소]를 누르세요."
        : $"Pairing with {peer}.\n\n        {code}\n\nIf both devices show the same number, press OK.\nIf the numbers differ, press Cancel.";
    public static string UnpairConfirm(string peer) => Ko
        ? $"{peer}과(와)의 연결을 해제할까요?\n다시 쓰려면 페어링을 새로 해야 합니다."
        : $"Unpair {peer}?\nYou will need to pair again to use it.";

    public static string PairModeHint => Ko
        ? "다른 기기의 Clipa에서도 '새 기기 연결'을 누르세요. (2분간 대기)"
        : "Choose 'Pair new device' in Clipa on the other device too. (waiting 2 minutes)";
    public static string PairDone(string peer) => Ko ? $"{peer}과(와) 연결되었습니다." : $"Paired with {peer}.";
    public static string PairFailed => Ko ? "페어링이 취소되었습니다." : "Pairing was cancelled.";
    public static string PairTimeout => Ko ? "연결할 기기를 찾지 못했습니다." : "No device found to pair with.";
    public static string FirstRun => Ko
        ? "이 아이콘을 눌러 '새 기기 연결'을 선택하세요."
        : "Click this icon and choose 'Pair new device'.";
}
