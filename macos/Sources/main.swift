// 진입점. 메뉴 막대 아이콘 하나와 메뉴가 전부다.
import AppKit
import ServiceManagement

/// 백그라운드 스레드 → 메인 런 루프.
/// DispatchQueue.main 을 쓰지 않는 이유: 메인 큐는 직렬이라, 그 안에서 모달 대화상자를 띄우면
/// 대화상자가 닫힐 때까지 뒤따르는 블록(수신한 클립보드, "상대가 취소함" 등)이 실행되지 않는다.
func onMain(_ block: @escaping () -> Void) {
    CFRunLoopPerformBlock(CFRunLoopGetMain(), CFRunLoopMode.commonModes.rawValue, block)
    CFRunLoopWakeUp(CFRunLoopGetMain())
}

final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private let historyMax = 5
    private var statusItem: NSStatusItem!
    private var node: Node!
    private var store: Store!
    private let notifier = Notifier()
    private let pasteboard = Pasteboard()
    private var history: [String] = []          // 최신이 앞. 메모리에만 둔다.
    private var paused = false
    private var timer: Timer?
    private var activity: NSObjectProtocol?
    private var pairAlertOpen = false
    private var cancelledHere = false

    func applicationDidFinishLaunching(_ notification: Notification) {
        // App Nap 방지: 창이 없는 앱은 타이머가 몇 초씩 밀릴 수 있다. 시스템 잠자기는 막지 않는다.
        activity = ProcessInfo.processInfo.beginActivity(options: [.userInitiatedAllowingIdleSystemSleep], reason: "Clipboard sync")

        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        let menu = NSMenu()
        menu.delegate = self
        menu.autoenablesItems = false
        statusItem.menu = menu

        store = Store(dir: Store.defaultDir)
        node = Node(store: store)
        node.clipReceived = { [weak self] text in onMain { self?.onClipReceived(text) } }
        node.stateChanged = { [weak self] in onMain { self?.updateIcon() } }
        node.pairingPrompt = { [weak self] token, peer, code in onMain { self?.showPairAlert(token, peer, code) } }
        node.pairingEnded = { [weak self] _, ok in onMain { self?.onPairingEnded(ok) } }
        node.pairingModeExpired = { [weak self] in onMain { self?.notify(L.pairTimeout, L.pairTimeoutDetail) } }
        node.start()
        updateIcon()
        if store.notify { notifier.authorize() }

        // 클립보드 변경 확인 (0.1초). 메뉴나 대화상자가 떠 있을 때도 돈다.
        let t = Timer(timeInterval: 0.1, repeats: true) { [weak self] _ in self?.poll() }
        t.tolerance = 0.02
        RunLoop.main.add(t, forMode: .common)
        timer = t

        _ = NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { [weak self] _ in
            self?.node.kick()
        }
    }

    func applicationWillTerminate(_ notification: Notification) {
        node.stop()
    }

    // ── 클립보드 ↔ 네트워크 ─────────────────────────────────────────────
    private func poll() {
        guard case .text(let text)? = pasteboard.poll() else { return }
        remember(text)
        if !paused { node.sendClip(text) }
    }

    private func onClipReceived(_ received: String) {
        if paused || received.isEmpty { return }
        let text = received.replacingOccurrences(of: "\r\n", with: "\n")     // macOS 는 CR 을 쓰지 않는다
        remember(text)
        if pasteboard.currentText == text { return }
        pasteboard.write(text, mark: true)

        if store.notify {
            let preview = label(text)
            if !preview.isEmpty { notifier.show(title: L.copiedOn(node.peerName ?? "?"), body: preview) }
        }
    }

    private func remember(_ text: String) {
        history.removeAll { $0 == text }
        history.insert(text, at: 0)
        if history.count > historyMax { history.removeLast() }
    }

    // ── 아이콘과 메뉴 ───────────────────────────────────────────────────
    private func statusText() -> String {
        let s: String
        if node.connected { s = L.connected(node.peerName ?? "?") }
        else if node.pairingMode { s = L.pairingMode }
        else if node.paired { s = L.searching(node.peerName ?? "?") }
        else { s = L.noDevice }
        return paused ? s + L.pausedSuffix : s
    }

    private func updateIcon() {
        let state: IconState = paused ? .paused : node.connected ? .connected : .searching
        statusItem.button?.image = StatusIcon.make(state)
        statusItem.button?.toolTip = "Clipa — " + statusText()
    }

    /// 텍스트를 한 줄 미리보기로: 공백을 정리하고 40자에서 자른다. 히스토리 메뉴와 알림이 같이 쓴다.
    private func label(_ text: String) -> String {
        var out = ""
        var shown = 0
        var space = false
        for ch in text.prefix(400) {
            if ch.isWhitespace || ch.isNewline {
                space = shown > 0
                continue
            }
            if shown >= 40 { return out + "…" }
            if space {
                out.append(" ")
                space = false
                shown += 1
            }
            out.append(ch)
            shown += 1
        }
        return out
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()

        let status = NSMenuItem(title: (node.connected ? "● " : "○ ") + statusText(), action: nil, keyEquivalent: "")
        status.isEnabled = false
        menu.addItem(status)
        menu.addItem(.separator())

        for (i, text) in history.enumerated() {
            // 메뉴가 열린 상태에서 숫자 1~5 를 누르면 바로 선택된다.
            let item = NSMenuItem(title: label(text), action: #selector(pickHistory(_:)), keyEquivalent: "\(i + 1)")
            item.keyEquivalentModifierMask = []
            item.target = self
            item.tag = i
            menu.addItem(item)
        }
        if !history.isEmpty { menu.addItem(.separator()) }

        add(menu, L.pause, #selector(togglePause), checked: paused)
        add(menu, L.notify, #selector(toggleNotify), checked: store.notify)
        // 앱에서는 켜져 있는데 시스템 설정에서 막혀 있으면, 조용히 안 뜨는 대신 알려 주고 설정으로 보낸다.
        if store.notify && notifier.blocked { add(menu, L.notifyBlocked, #selector(openNotificationSettings)) }
        notifier.refresh()      // 다음에 메뉴를 열 때 반영된다
        add(menu, node.pairingMode ? L.pairCancel : L.pair, #selector(togglePairing))
        if node.paired { add(menu, L.unpair(node.peerName ?? "?"), #selector(unpair)) }
        menu.addItem(.separator())
        add(menu, L.autoStart, #selector(toggleAutoStart), checked: SMAppService.mainApp.status == .enabled)
        add(menu, L.quit, #selector(quit))
    }

    private func add(_ menu: NSMenu, _ title: String, _ action: Selector, checked: Bool = false) {
        let item = NSMenuItem(title: title, action: action, keyEquivalent: "")
        item.target = self
        item.state = checked ? .on : .off
        menu.addItem(item)
    }

    @objc private func pickHistory(_ sender: NSMenuItem) {
        guard history.indices.contains(sender.tag) else { return }
        // 표식 없이 쓴다 → 일반 복사처럼 감지되어 상대에게도 전송된다.
        pasteboard.write(history[sender.tag], mark: false)
    }

    @objc private func togglePause() {
        paused.toggle()
        updateIcon()
    }

    @objc private func toggleNotify() {
        store.setNotify(!store.notify)
        if store.notify { notifier.authorize() }
    }

    @objc private func openNotificationSettings() {
        let id = Bundle.main.bundleIdentifier ?? ""
        if let url = URL(string: "x-apple.systempreferences:com.apple.Notifications-Settings.extension?id=\(id)") {
            NSWorkspace.shared.open(url)
        }
    }

    @objc private func togglePairing() {
        if node.pairingMode { node.cancelPairingMode() } else { node.enterPairingMode() }
    }

    @objc private func unpair() {
        let alert = NSAlert()
        alert.messageText = L.unpairConfirm(node.peerName ?? "?")
        alert.informativeText = L.unpairDetail
        alert.addButton(withTitle: L.ok)
        alert.addButton(withTitle: L.cancel)
        NSApp.activate(ignoringOtherApps: true)
        if alert.runModal() == .alertFirstButtonReturn { node.unpair() }
    }

    @objc private func toggleAutoStart() {
        do {
            if SMAppService.mainApp.status == .enabled { try SMAppService.mainApp.unregister() }
            else { try SMAppService.mainApp.register() }
        } catch {
            info(L.autoStart, error.localizedDescription)
        }
    }

    @objc private func quit() {
        NSApp.terminate(nil)
    }

    private func info(_ title: String, _ detail: String = "") {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = detail
        NSApp.activate(ignoringOtherApps: true)
        alert.runModal()
    }

    /// 다른 대화상자가 닫힌 뒤에 알림을 띄운다.
    /// (기본 모드 타이머는 모달 대화상자가 떠 있는 동안에는 울리지 않는다 → 대화상자가 겹치지 않는다.)
    private func notify(_ title: String, _ detail: String = "") {
        Timer.scheduledTimer(withTimeInterval: 0.2, repeats: false) { [weak self] _ in self?.info(title, detail) }
    }

    // ── 페어링 ──────────────────────────────────────────────────────────
    private func showPairAlert(_ token: AnyObject, _ peer: String, _ code: String) {
        let alert = NSAlert()
        alert.messageText = L.pairTitle(peer)
        alert.informativeText = L.pairText(String(code.prefix(3)) + " " + String(code.suffix(3)))
        alert.addButton(withTitle: L.ok)
        alert.addButton(withTitle: L.cancel)
        NSApp.activate(ignoringOtherApps: true)
        pairAlertOpen = true
        let response = alert.runModal()
        pairAlertOpen = false
        cancelledHere = response == .alertSecondButtonReturn
        // 이미 끝난 시도(상대가 취소했거나 시간 초과)면 Node 가 무시한다.
        node.confirmPairing(token, response == .alertFirstButtonReturn)
    }

    private func onPairingEnded(_ ok: Bool) {
        // 상대가 취소했거나 시간이 지났는데 대화상자가 아직 떠 있으면 닫는다.
        if pairAlertOpen { NSApp.abortModal() }
        updateIcon()
        // 내가 직접 취소한 경우에는 다시 알릴 필요가 없다.
        if !ok && !cancelledHere { notify(L.pairFailed) }
        cancelledHere = false
    }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.accessory)     // Dock 아이콘 없음
app.run()
