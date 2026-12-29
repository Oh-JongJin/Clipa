// 화면 문구. 시스템 언어가 한국어면 한국어, 아니면 영어.
import Foundation

enum L {
    private static let ko = Locale.preferredLanguages.first?.hasPrefix("ko") ?? false

    static func connected(_ peer: String) -> String { ko ? "\(peer) 연결됨" : "Connected to \(peer)" }
    static func searching(_ peer: String) -> String { ko ? "\(peer) 찾는 중…" : "Looking for \(peer)…" }
    static var pairingMode: String { ko ? "연결할 기기 찾는 중…" : "Looking for a device to pair…" }
    static var noDevice: String { ko ? "연결된 기기 없음" : "No device paired" }
    static var pausedSuffix: String { ko ? " (일시정지)" : " (paused)" }

    static var pause: String { ko ? "동기화 일시정지" : "Pause Sync" }
    static var notify: String { ko ? "받을 때 알림" : "Notify on Receive" }
    static var notifyBlocked: String {
        ko ? "    알림이 시스템 설정에서 꺼져 있음 — 설정 열기…" : "    Notifications are off in System Settings — Open…"
    }
    static func copiedOn(_ peer: String) -> String { ko ? "\(peer)에서 복사됨" : "Copied on \(peer)" }
    static var pair: String { ko ? "새 기기 연결" : "Pair New Device" }
    static var pairCancel: String { ko ? "새 기기 연결 취소" : "Cancel Pairing" }
    static func unpair(_ peer: String) -> String { ko ? "\(peer) 연결 해제" : "Unpair \(peer)" }
    static var autoStart: String { ko ? "로그인 시 자동 시작" : "Start at Login" }
    static var quit: String { ko ? "종료" : "Quit" }
    static var ok: String { ko ? "확인" : "OK" }
    static var cancel: String { ko ? "취소" : "Cancel" }

    static func pairTitle(_ peer: String) -> String { ko ? "\(peer)과(와) 연결합니다" : "Pairing with \(peer)" }
    static func pairText(_ code: String) -> String {
        ko ? "\(code)\n\n두 기기에 같은 숫자가 보이면 확인을 누르세요.\n숫자가 다르면 취소를 누르세요."
           : "\(code)\n\nIf both devices show the same number, press OK.\nIf the numbers differ, press Cancel."
    }
    static func unpairConfirm(_ peer: String) -> String { ko ? "\(peer)과(와)의 연결을 해제할까요?" : "Unpair \(peer)?" }
    static var unpairDetail: String { ko ? "다시 쓰려면 페어링을 새로 해야 합니다." : "You will need to pair again to use it." }

    static var pairFailed: String { ko ? "페어링이 취소되었습니다." : "Pairing was cancelled." }
    static var pairTimeout: String { ko ? "연결할 기기를 찾지 못했습니다." : "No device found to pair with." }
    static var pairTimeoutDetail: String {
        ko ? "다른 기기의 Clipa에서도 '새 기기 연결'을 눌렀는지, 두 기기가 같은 와이파이에 있는지 확인하세요."
           : "Check that you chose 'Pair New Device' in Clipa on the other device and that both are on the same Wi-Fi."
    }
}
