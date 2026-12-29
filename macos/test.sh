#!/bin/bash
# macOS 구현 검증: 테스트 벡터(Windows 구현과의 호환성) + 같은 맥 안의 두 노드 루프백.
#   ./test.sh
#   ./test.sh serve [포트]   Windows 구현과 실제 네트워크로 통신하는 테스트의 맥 쪽 (기본 41500)
#   ./test.sh serve 41500 discover   같은 테스트를, 주소 없이 비콘으로 서로를 찾게 해서
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p build
swiftc -swift-version 5 Sources/Protocol.swift Sources/Store.swift Sources/Node.swift Tests/main.swift -o build/clipa-tests
if [ "${1:-}" = serve ]; then
    # Windows 쪽 `Clipa.Tests interop <이 맥의 IP>` 와 짝을 이루는 테스트 서버
    exec build/clipa-tests serve "${2:-41500}" "${3:-}"
fi
build/clipa-tests ../protocol/vectors.json
