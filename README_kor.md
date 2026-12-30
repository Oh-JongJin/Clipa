<p align="center">
  <img src="docs/assets/icon-240.png" alt="" width="96" />
</p>

<h1 align="center">Clipa</h1>

<p align="center">
  <b>한쪽에서 복사하고, 다른 쪽에서 붙여넣기.</b><br />
  같은 네트워크에 있는 Windows와 macOS가 텍스트 클립보드를 공유합니다. 서버도 계정도 없습니다.
</p>

<p align="center">
  <a href="https://oh-jongjin.github.io/Clipa/"><b>웹사이트</b></a> ·
  <a href="https://github.com/Oh-JongJin/Clipa/releases/latest"><b>다운로드</b></a> ·
  <a href="#설치">설치</a> ·
  <a href="#동작-방식">동작 방식</a> ·
  <a href="README.md">English</a>
</p>

<p align="center">
  <a href="https://github.com/Oh-JongJin/Clipa/releases/latest"><img src="https://img.shields.io/github/v/release/Oh-JongJin/Clipa?label=latest&amp;color=2f6fed" alt="최신 버전" /></a>
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4?logo=windows" alt="Windows 10/11" />
  <img src="https://img.shields.io/badge/macOS-13%2B-000000?logo=apple" alt="macOS 13+" />
  <a href="LICENSE"><img src="https://img.shields.io/github/license/Oh-JongJin/Clipa" alt="MIT 라이선스" /></a>
</p>

<p align="center">
  <a href="https://oh-jongjin.github.io/Clipa/"><img src="docs/howtouse_kor.gif" alt="Windows PC와 Mac이 나란히 있습니다. Windows에서 텍스트 한 줄을 복사하면 Mac에 알림이 뜨고, 그 텍스트를 Mac에 붙여넣습니다. 이어서 Mac에서 Windows로 똑같이 합니다. 그다음 Windows에서 Clipa 메뉴를 열어 숫자 키로 이전 텍스트를 고르고, 그 텍스트를 Mac에 붙여넣습니다." width="860" /></a><br />
  <sub>그림으로 보여 주는 예시입니다. <a href="https://oh-jongjin.github.io/Clipa/">웹사이트</a>에서는 직접 눌러 볼 수 있습니다.</sub>
</p>

## 기능

- **여기서 복사, 저기서 붙여넣기**: 한 컴퓨터에서 복사한 텍스트가 바로 다른 컴퓨터의 클립보드에 들어갑니다. 양방향으로 동작합니다.
- **서버도 계정도 없음**: 두 컴퓨터가 로컬 네트워크에서 서로를 찾아 직접 통신합니다. 인터넷으로 나가는 것이 없습니다.
- **암호화**: 양쪽 화면에 같은 6자리 숫자가 뜨는지 확인해 한 번 페어링합니다. 그 뒤의 모든 메시지는 AES-256-GCM으로 암호화됩니다.
- **비밀번호는 보내지 않음**: 비밀번호 관리자가 민감하다고 표시한 내용은 전송하지 않습니다. 복사한 파일도 보내지 않습니다.
- **최근 5개를 메뉴에서**: 아이콘을 누르면 최근 텍스트 5개가 보입니다. 고르거나 `1`~`5`를 누르면 양쪽 클립보드에 다시 들어갑니다.
- **조용한 알림**: 텍스트를 받으면 한 줄 미리보기가 담긴 알림이 소리 없이 뜹니다. 메뉴에서 끌 수 있습니다.
- **Mac을 거쳐 iPhone까지**: iPhone에서 복사한 텍스트가 Windows로 가고, Windows에서 복사한 텍스트가 iPhone으로 갑니다. **iPhone이 Mac에 Apple의 공통 클립보드로 연결되어 있을 때만** 동작합니다. 두 기기가 같은 Apple 계정에 로그인되어 있고, Bluetooth·Wi-Fi·Handoff가 켜져 있고, 서로 가까이 있어야 합니다. iPhone에 설치할 것은 없습니다.
- **작음**: Windows는 런타임 설치가 필요 없는 2MB `.exe`, macOS는 1MB 미만의 앱입니다. 창이 없고 트레이·메뉴 막대 아이콘만 있습니다.
- **텍스트만**: 일반 텍스트와 웹 주소, 최대 1MB. 이미지·파일·서식은 일부러 뺐습니다.
- **남기지 않음**: 히스토리는 메모리에만 있고 종료하면 사라집니다. 클립보드 내용을 디스크에 쓰지 않고, 데이터를 수집하지 않습니다.

## 스크린샷

<p align="center">
  <img src="docs/screenshot_kor.png" alt="Windows의 Clipa 메뉴: 맨 위에 연결된 Mac, 그 아래 숫자가 붙은 최근 텍스트 5개, 그리고 설정 항목. 옆에는 Mac에서 텍스트가 왔을 때 뜨는 알림이 있습니다." width="760" /><br />
  <sub>Windows 앱의 실제 모습입니다. 텍스트는 예시입니다. 트레이 아이콘을 누르면 나오는 메뉴와, 텍스트를 받았을 때의 알림.</sub>
</p>

## 설치

설치 프로그램은 없습니다. [최신 릴리스](https://github.com/Oh-JongJin/Clipa/releases/latest)에서 내려받아 압축을 풀고 실행합니다. 코드 서명이 없어서 두 시스템 모두 처음 열 때 경고를 띄웁니다.

**Windows 10 / 11**

1. `Clipa_vX.Y.Z_Windows.zip`을 내려받아 `Clipa.exe`를 원하는 폴더에 풉니다.
2. 실행합니다. SmartScreen이 뜨면 **추가 정보** → **실행**을 누릅니다.
3. Windows 방화벽이 물으면 **허용**을 누릅니다.

**macOS 13 이상**

1. `Clipa_vX.Y.Z_macOS.zip`을 내려받아 압축을 풀고 `Clipa.app`을 응용 프로그램 폴더로 옮깁니다.
2. 엽니다. macOS가 막으면 **시스템 설정 → 개인정보 보호 및 보안**에서 **그래도 열기**를 누릅니다.
3. 이어서 뜨는 두 요청(로컬 네트워크의 기기 찾기, 알림)을 허용합니다.

**두 컴퓨터 페어링 (한 번만)**

1. 양쪽에서 Clipa 아이콘을 눌러 **새 기기 연결**을 고릅니다.
2. 양쪽 화면에 6자리 숫자가 뜹니다. 숫자가 같으면 양쪽에서 **확인**을 누릅니다.

그 뒤로는 둘 다 실행 중이면 알아서 연결됩니다. 메뉴에서 **로그인 시 자동 시작**을 켜 두면 계속 그렇게 유지됩니다.

두 컴퓨터가 서로를 찾지 못하면 네트워크가 브로드캐스트를 막고 있을 수 있습니다. `config.json`의 `peer_host`에 상대 컴퓨터의 IP 주소를 적으세요 (Windows `%LOCALAPPDATA%\Clipa`, macOS `~/Library/Application Support/Clipa`). 일부 게스트·사무실 네트워크는 기기끼리의 통신 자체를 막는데, 그런 곳에서는 Clipa가 동작할 수 없습니다.

## 동작 방식

- **탐색**: 연결되지 않은 컴퓨터가 3초마다 작은 UDP 브로드캐스트를 보냅니다. 연결되면 멈춥니다.
- **페어링**: 커밋을 곁들인 임시 ECDH P-256 교환을 하고, 양쪽 화면의 6자리 숫자로 확인합니다. 공유 키는 Windows에서는 DPAPI로, macOS에서는 본인만 읽을 수 있는 파일로 저장합니다.
- **세션**: TCP 연결 하나, 길이 프리픽스 프레임, 연결마다 새 키를 쓰는 AES-256-GCM.
- **루프 없음**: Clipa가 클립보드에 쓴 내용에는 표식을 붙여서, 받은 텍스트를 되돌려 보내지 않습니다.

전체 설계는 [DESIGN.md](DESIGN.md)에 있습니다. 두 앱 모두 시스템이 제공하는 것만 쓰며, 외부 라이브러리가 없습니다.

## 빌드

**Windows**는 .NET 9 SDK와 Visual Studio의 "C++를 사용한 데스크톱 개발" 워크로드(Native AOT 링커)가 필요합니다.

```
dotnet publish windows/Clipa -c Release
```

결과물은 `windows/Clipa/bin/Release/net9.0-windows/win-x64/publish/Clipa.exe`입니다.

**macOS**는 Xcode 또는 Command Line Tools가 필요합니다.

```
cd macos && ./build.sh
```

결과물은 `macos/build/Clipa.app`이고 Apple Silicon과 Intel을 모두 지원합니다.

## 테스트

| 명령 | 확인하는 것 |
|---|---|
| `dotnet run --project windows/Clipa.Tests -- protocol/vectors.json` | Windows 구현: 테스트 벡터, 페어링, 재연결, 탐색 |
| `cd macos && ./test.sh` | macOS 구현: 테스트 벡터, 페어링, 재연결 |
| `python protocol/verify_vectors.py` | 테스트 벡터 자체 (명세만 보고 다시 계산하는 제3의 구현) |
| `dotnet run --project windows/Clipa.Tests -- e2e <Clipa.exe 경로>` | 실제 Windows 앱: 클립보드 왕복, 되돌려 보내지 않음, 민감 내용 제외, 히스토리 메뉴 |
| 맥에서 `./test.sh serve`, Windows에서 `... -- interop <맥 IP>` | 두 구현이 실제 네트워크로 통하는지 |
| `... -- mace2e <맥 IP> <맥의 Clipa.app 경로> ssh user@맥` | 맥의 실제 앱: 클립보드 왕복, 민감 내용·파일 복사 제외 |

두 앱은 C#과 Swift로 따로 작성됐습니다. 둘을 호환되게 묶어 주는 것이 `protocol/vectors.json`이며, 양쪽이 정확히 같은 바이트를 만들어야 합니다. 프로토콜을 바꾸면 `dotnet run --project windows/Clipa.Tests -- gen protocol/vectors.json`으로 벡터를 다시 만들고 위 테스트를 모두 돌립니다.

`e2e`와 `mace2e`는 실행 중 몇 초간 실제 클립보드를 건드리고, 끝나면 텍스트를 되돌립니다.

## 폴더

```
DESIGN.md            설계 문서
protocol/            테스트 벡터와 독립 검증 스크립트
windows/Clipa/       Windows 앱 (C#, Native AOT)
  Core/              프로토콜·네트워크·저장 (UI 없음)
  App/               트레이, 메뉴, 클립보드
windows/Clipa.Tests/ Windows 테스트
macos/Sources/       macOS 앱 (Swift, AppKit)
macos/Tests/         macOS 테스트
docs/                웹사이트 (GitHub Pages), README의 GIF와 스크린샷
tools/make_icon.py   앱·웹사이트 아이콘 생성
tools/readme-gif/    README의 GIF 제작 (웹사이트의 데모를 프레임 단위로 촬영)
tools/site/          스크린샷 합성, 공유용 이미지
```

`windows/Clipa/Core/Node.cs`와 `macos/Sources/Node.swift`는 같은 규칙을 두 언어로 쓴 것입니다. 한쪽을 고치면 다른 쪽도 고칩니다.

## 라이선스

[MIT](LICENSE)
