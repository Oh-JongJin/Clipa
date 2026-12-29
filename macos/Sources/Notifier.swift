// 받았을 때 띄우는 알림. 소리 없이, 항상 하나만 남게 한다.
import Foundation
import UserNotifications

final class Notifier: NSObject, UNUserNotificationCenterDelegate {
    private static let id = "clip"
    private var reported = false
    /// 시스템 설정에서 이 앱의 알림이 꺼져 있다. 이때는 요청해도 권한 창 없이 바로 거절된다.
    /// 메인 스레드에서만 읽고 쓴다.
    private(set) var blocked = false

    private var center: UNUserNotificationCenter { UNUserNotificationCenter.current() }

    /// 알림 권한을 묻는다. 시스템은 처음 한 번만 실제로 창을 띄우고, 그 뒤로는 저장된 답을 바로 돌려준다.
    /// 앱을 켤 때 미리 불러 두면, 작업 중에 첫 텍스트를 받는 순간 권한 창이 끼어들지 않는다.
    func authorize(_ then: ((Bool) -> Void)? = nil) {
        let center = self.center
        center.delegate = self
        center.requestAuthorization(options: [.alert]) { [weak self] granted, error in
            if let me = self, !me.reported {
                me.reported = true
                NSLog("Clipa: notifications %@ %@", granted ? "allowed" : "not allowed", error?.localizedDescription ?? "")
            }
            self?.refresh()
            then?(granted)
        }
    }

    /// 시스템 설정의 현재 상태를 다시 읽는다 (사용자가 설정을 바꿨을 수 있다).
    func refresh() {
        center.getNotificationSettings { [weak self] settings in
            let denied = settings.authorizationStatus == .denied
            DispatchQueue.main.async { self?.blocked = denied }
        }
    }

    func show(title: String, body: String) {
        let center = self.center
        authorize { granted in
            guard granted else { return }

            let content = UNMutableNotificationContent()
            content.title = title
            content.body = body
            // sound 를 지정하지 않으면 무음이다.

            // 같은 식별자로 다시 넣으면 이전 알림을 대체한다 → 알림 센터에 쌓이지 않는다.
            center.removeDeliveredNotifications(withIdentifiers: [Notifier.id])
            center.add(UNNotificationRequest(identifier: Notifier.id, content: content, trigger: nil)) { error in
                if let e = error { NSLog("Clipa: notification failed: %@", e.localizedDescription) }
            }
        }
    }

    /// 앱이 앞에 있다고 판단될 때도 배너를 띄운다 (기본값은 띄우지 않음).
    func userNotificationCenter(_ center: UNUserNotificationCenter, willPresent notification: UNNotification,
                                withCompletionHandler completionHandler: @escaping (UNNotificationPresentationOptions) -> Void) {
        completionHandler([.banner])
    }
}
