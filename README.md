<p align="center">
  <img src="docs/assets/icon-240.png" alt="" width="96" />
</p>

<h1 align="center">Clipa</h1>

<p align="center">
  <b>Copy on one computer, paste on the other.</b><br />
  Clipa shares the text clipboard between Windows and macOS on the same network. No server, no account.
</p>

<p align="center">
  <a href="https://oh-jongjin.github.io/Clipa/en/"><b>Website</b></a> ·
  <a href="https://github.com/Oh-JongJin/Clipa/releases/latest"><b>Download</b></a> ·
  <a href="#install">Install</a> ·
  <a href="#how-it-works">How it works</a> ·
  <a href="README_kor.md">한국어</a>
</p>

<p align="center">
  <a href="https://github.com/Oh-JongJin/Clipa/releases/latest"><img src="https://img.shields.io/github/v/release/Oh-JongJin/Clipa?label=latest&amp;color=2f6fed" alt="Latest version" /></a>
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4?logo=windows" alt="Windows 10/11" />
  <img src="https://img.shields.io/badge/macOS-13%2B-000000?logo=apple" alt="macOS 13+" />
  <a href="LICENSE"><img src="https://img.shields.io/github/license/Oh-JongJin/Clipa" alt="MIT license" /></a>
</p>

<p align="center">
  <a href="https://oh-jongjin.github.io/Clipa/en/"><img src="docs/howtouse.gif" alt="A Windows PC and a Mac side by side. A line of text is copied on Windows, a notification appears on the Mac, and the text is pasted there. Then the same from the Mac to Windows. Then the Clipa menu is opened on Windows, a number key picks an earlier text from its list, and that text is pasted on the Mac." width="860" /></a><br />
  <sub>An illustration, not a recording. You can try it yourself on the <a href="https://oh-jongjin.github.io/Clipa/en/">website</a>.</sub>
</p>

## Features

- **Copy here, paste there**: text you copy on one computer is on the other one's clipboard right away. It works in both directions.
- **No server, no account**: the two computers find each other on the local network and talk directly. Nothing goes to the internet.
- **Encrypted**: you pair once by checking that both screens show the same 6-digit number. After that every message is encrypted with AES-256-GCM.
- **Passwords stay where they are**: clipboard content that a password manager marks as sensitive is not sent. Copied files are not sent either.
- **Last five in the menu**: click the icon to see the five most recent texts. Click one, or press `1` to `5`, to put it back on both clipboards.
- **A quiet notification**: when text arrives you get a silent notification with a one-line preview. You can turn it off in the menu.
- **iPhone too, through your Mac**: text you copy on an iPhone reaches Windows, and text you copy on Windows reaches the iPhone. This works only while the iPhone is linked to the Mac with Apple's Universal Clipboard: both signed in to the same Apple Account, with Bluetooth, Wi-Fi and Handoff on, and near each other. Nothing is installed on the iPhone.
- **Small**: a 2 MB `.exe` with no runtime to install on Windows, and an app under 1 MB on macOS. No window, only an icon in the tray or the menu bar.
- **Text only**: plain text and web addresses, up to 1 MB. Images, files and formatting are left out on purpose.
- **Nothing kept**: the history lives in memory and is gone when you quit. Clipa writes no clipboard content to disk and collects no data.

## Screenshots

<p align="center">
  <img src="docs/screenshot.png" alt="The Clipa menu on Windows: the connected Mac at the top, the five most recent texts with a number beside each, and the settings below. Next to it, the notification that appears when text arrives from the Mac." width="760" /><br />
  <sub>The Windows app, with sample text: the menu behind the tray icon, and the notification when text arrives.</sub>
</p>

## Install

There is no installer. Download from the [latest release](https://github.com/Oh-JongJin/Clipa/releases/latest), extract and run. Clipa is not code-signed, so both systems warn the first time you open it.

**Windows 10 / 11**

1. Download `Clipa_vX.Y.Z_Windows.zip` and extract `Clipa.exe` to a folder of your choice.
2. Run it. If SmartScreen appears, choose **More info**, then **Run anyway**.
3. If Windows Firewall asks, choose **Allow**.

**macOS 13 or later**

1. Download `Clipa_vX.Y.Z_macOS.zip`, extract it and move `Clipa.app` to Applications.
2. Open it. If macOS blocks it, go to **System Settings → Privacy & Security** and choose **Open Anyway**.
3. Allow the two requests that follow: finding devices on your local network, and notifications.

**Pair the two computers (once)**

1. Click the Clipa icon on both computers and choose **Pair new device**.
2. Both screens show a 6-digit number. If the numbers are the same, press **OK** on both.

From then on they connect by themselves whenever both are running. Turn on **Start at login** in the menu to keep it that way.

If the two computers cannot find each other, the network may be blocking broadcasts. Put the other computer's IP address in `peer_host` in `config.json` (`%LOCALAPPDATA%\Clipa` on Windows, `~/Library/Application Support/Clipa` on macOS). Some guest and office networks stop devices from reaching each other at all, and Clipa cannot work there.

## How it works

- **Discovery**: a computer that is not connected sends a small UDP broadcast every 3 seconds. It stops once connected.
- **Pairing**: an ephemeral ECDH P-256 exchange with a commitment, confirmed by the 6-digit number on both screens. The shared key is stored with DPAPI on Windows and in a file only you can read on macOS.
- **Session**: one TCP connection, length-prefixed frames, AES-256-GCM with a fresh key for every connection.
- **No loops**: Clipa marks what it writes to the clipboard, so received text is never sent back.

The full design is in [DESIGN.md](DESIGN.md) (in Korean). Both apps use only what the system provides: there are no third-party libraries.

## Build

**Windows** needs the .NET 9 SDK and the Visual Studio workload "Desktop development with C++" (the Native AOT linker).

```
dotnet publish windows/Clipa -c Release
```

The result is `windows/Clipa/bin/Release/net9.0-windows/win-x64/publish/Clipa.exe`.

**macOS** needs Xcode or the Command Line Tools.

```
cd macos && ./build.sh
```

The result is `macos/build/Clipa.app`, for Apple Silicon and Intel.

## Test

| Command | What it checks |
|---|---|
| `dotnet run --project windows/Clipa.Tests -- protocol/vectors.json` | The Windows implementation: test vectors, pairing, reconnecting, discovery |
| `cd macos && ./test.sh` | The macOS implementation: test vectors, pairing, reconnecting |
| `python protocol/verify_vectors.py` | The test vectors themselves, recomputed from the spec by a third implementation |
| `dotnet run --project windows/Clipa.Tests -- e2e <path to Clipa.exe>` | The real Windows app: clipboard both ways, no echo, sensitive content, the history menu |
| `./test.sh serve` on the Mac, `... -- interop <Mac IP>` on Windows | The two implementations talking over a real network |

The two apps are written separately, in C# and in Swift. `protocol/vectors.json` is what keeps them compatible: both must produce exactly the same bytes. The `e2e` test touches the real clipboard for a few seconds and puts the text back afterwards.

## License

[MIT](LICENSE)
