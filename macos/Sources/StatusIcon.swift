// 메뉴 막대 아이콘. 파일 없이 그 자리에서 그린다. 템플릿 이미지라 메뉴 막대 색에 맞춰 자동으로 반전된다.
// windows/Clipa/App/Tray.cs, tools/make_icon.py 와 같은 도형이다 (0~1 단위 좌표, 위가 0).
import AppKit

enum IconState {
    case searching, connected, paused
}

enum StatusIcon {
    static func make(_ state: IconState) -> NSImage {
        let s: CGFloat = 18
        let image = NSImage(size: NSSize(width: s, height: s), flipped: true) { _ in
            func rounded(_ x0: CGFloat, _ y0: CGFloat, _ x1: CGFloat, _ y1: CGFloat, _ r: CGFloat) -> NSBezierPath {
                NSBezierPath(roundedRect: NSRect(x: x0 * s, y: y0 * s, width: (x1 - x0) * s, height: (y1 - y0) * s),
                             xRadius: r * s, yRadius: r * s)
            }
            NSColor.black.setFill()
            NSColor.black.setStroke()

            // 몸통: 연결됨 = 채움, 그 외 = 테두리만
            if state == .connected {
                rounded(0.16, 0.14, 0.84, 0.97, 0.12).fill()
            } else {
                let w: CGFloat = 0.095
                let outline = rounded(0.16 + w / 2, 0.14 + w / 2, 0.84 - w / 2, 0.97 - w / 2, 0.12 - w / 2)
                outline.lineWidth = w * s
                outline.stroke()
                if state == .paused {
                    NSBezierPath(rect: NSRect(x: 0.35 * s, y: 0.47 * s, width: 0.10 * s, height: 0.30 * s)).fill()
                    NSBezierPath(rect: NSRect(x: 0.55 * s, y: 0.47 * s, width: 0.10 * s, height: 0.30 * s)).fill()
                }
            }

            // 집게: 둘레를 지워 틈을 만든 뒤 그린다
            let gap: CGFloat = 0.065
            NSGraphicsContext.current?.compositingOperation = .clear
            rounded(0.34 - gap, 0.03 - gap, 0.66 + gap, 0.27 + gap, 0.07 + gap).fill()
            NSGraphicsContext.current?.compositingOperation = .sourceOver
            rounded(0.34, 0.03, 0.66, 0.27, 0.07).fill()
            return true
        }
        image.isTemplate = true
        return image
    }
}
