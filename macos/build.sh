#!/bin/bash
# Clipa.app 빌드 (Xcode 프로젝트 없이 swiftc 만 사용).
#   ./build.sh          → build/Clipa.app (Apple Silicon + Intel 유니버설)
# 필요: Xcode 또는 Command Line Tools (xcode-select --install)
set -euo pipefail
cd "$(dirname "$0")"

APP=build/Clipa.app
MIN=13.0
rm -rf build
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"

for ARCH in arm64 x86_64; do
    swiftc -O -swift-version 5 -target "$ARCH-apple-macos$MIN" Sources/*.swift -o "build/Clipa-$ARCH"
done
lipo -create -output "$APP/Contents/MacOS/Clipa" build/Clipa-arm64 build/Clipa-x86_64
rm build/Clipa-arm64 build/Clipa-x86_64
cp Info.plist "$APP/Contents/Info.plist"
# 릴리스 빌드는 태그의 버전을 넣는다 (VERSION=1.2.3 ./build.sh)
if [ -n "${VERSION:-}" ]; then
    /usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $VERSION" "$APP/Contents/Info.plist"
fi

# 아이콘: Resources/AppIcon.png (1024px, tools/make_icon.py 가 만든다) → AppIcon.icns
if [ -f Resources/AppIcon.png ]; then
    SET=build/AppIcon.iconset
    mkdir -p "$SET"
    for S in 16 32 128 256 512; do
        sips -z $S $S Resources/AppIcon.png --out "$SET/icon_${S}x${S}.png" >/dev/null
        sips -z $((S * 2)) $((S * 2)) Resources/AppIcon.png --out "$SET/icon_${S}x${S}@2x.png" >/dev/null
    done
    iconutil -c icns "$SET" -o "$APP/Contents/Resources/AppIcon.icns"
    rm -rf "$SET"
fi

# 개발자 인증서 없이 로컬 서명(ad-hoc). 다른 맥으로 옮기면 처음 열 때 Gatekeeper 경고가 뜬다.
codesign --force --sign - "$APP"

echo "built $APP ($(du -sh "$APP" | cut -f1))"
