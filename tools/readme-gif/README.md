# README pictures

`docs/howtouse.gif` (English) and `docs/howtouse_kor.gif` (Korean) are not screen recordings.
They are the drawn demo of the website (`docs/assets/site.js`), played through a fixed story and
photographed frame by frame in a headless browser. Make them again whenever the website's demo changes.

```
pip install -r tools/readme-gif/requirements.txt
python tools/readme-gif/make.py          # both, into docs/
python tools/readme-gif/make.py ko       # one of them
python tools/readme-gif/make.py --out some/folder --keep-frames some/frames
```

Needs Python 3.10 or later and Edge or Chrome. Set `CLIPA_BROWSER` to the browser's program file
if it is not found.

| File | What it does |
|---|---|
| `make.py` | Records and builds both pictures |
| `capture.py` | Opens the page in the browser and saves one PNG every 40 ms of the story's own clock |
| `capture.html` | The page: the website's style and script, nothing else around the stage |
| `story.js` | What happens: Windows to the Mac, the Mac to Windows, then the history menu and a number key |
| `build_gif.py` | PNG frames to one GIF, then reads the GIF back and compares every frame |

Things to know:

- `capture.py` reads names out of `site.js` (`buildStage`, `doCopy`, ...). If those are renamed,
  change `EXPORT` in `capture.py` and the calls in `story.js`.
- The loop starts at frame 150 (`FIRST_FRAME` in `make.py`), where the text has just been pasted on the
  Mac, so the still picture GitHub shows before the GIF plays says something. Check it again when the
  story changes.
- The story ends the way it began (empty lines, nothing selected), so the loop closes without a jump.
- The palette has 255 colours: 96 for the first picture, the flat colours used most as they are,
  the rest spread over what remains, and 24 kept back for the colours all of that is furthest from
  (small plain things such as a red button, which a palette made by area would turn orange).
- Two recordings can differ in a few anti-aliased pixels of text, so a new file is not always
  byte for byte the old one.

The capture tools were first written for [Groupa](https://github.com/Oh-JongJin/Groupa) and are the same here
apart from the story.
