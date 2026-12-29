# Website pictures

| Picture | Made by |
|---|---|
| `docs/assets/icon-*.png`, `docs/favicon.ico` | `python tools/make_icon.py` |
| `docs/assets/og.png` (shown when the address is shared) | `python tools/site/make_og.py` |
| `docs/screenshot.png`, `docs/screenshot_kor.png` | the two steps below |
| `docs/howtouse.gif`, `docs/howtouse_kor.gif` | [`tools/readme-gif`](../readme-gif/README.md) |

## Screenshots

They are of the real Windows app. First the app is run with sample text and its menu and notification are captured,
then the captures are arranged on one picture.

```
dotnet publish windows/Clipa -c Release
dotnet run --project windows/Clipa.Tests -- shots windows/Clipa/bin/Release/net9.0-windows/win-x64/publish/Clipa.exe raw/en en
dotnet run --project windows/Clipa.Tests -- shots windows/Clipa/bin/Release/net9.0-windows/win-x64/publish/Clipa.exe raw/ko ko
python tools/site/compose_shots.py raw
```

Things to know:

- Quit Clipa first: only one can run at a time. The capture uses a folder of its own, so your pairing is not touched.
- It uses the real clipboard for about twenty seconds and puts the text back afterwards. **Do not copy anything
  on the PC meanwhile.** What you copy would land in the menu that is being photographed; the tool notices this,
  throws the captures away and asks you to run it again.
- The notification's window is larger than the card it shows, so the raw capture has a piece of your desktop
  around it. `compose_shots.py` keeps the card only. Look at the finished pictures before publishing them, and
  do not publish the raw captures.
- Needs Pillow (`pip install Pillow`).
