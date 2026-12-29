"""Frames -> one looping GIF with a shared palette; unchanged pixels are left transparent.

usage: build_gif.py <frames dir> <out.gif> [frame ms] [first frame] [background colours]
"""
import glob, sys
import numpy as np
from PIL import Image

TRANSPARENT = 255
EXACT = 72          # palette entries that are colours of the picture as they are
MISSED = 24         # entries kept back for the colours the rest of the palette is furthest from


def colours(pixels, count):
    strip = Image.fromarray(pixels.reshape(1, -1, 3))
    q = strip.quantize(colors=count, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE)
    return q.getpalette()[: count * 3]


def most_used(pixels, count):
    values, counts = np.unique(pixels, axis=0, return_counts=True)
    return values[np.argsort(-counts)[:count]]


def missed(pixels, table, count, at_least=12):
    """The colours the palette is furthest from, one at a time: small but plain things (a red button, a green
    tile) that neither "most used" nor a median cut over large gradients leaves room for."""
    values, counts = np.unique(pixels, axis=0, return_counts=True)
    values = values[counts >= at_least].astype(int)       # not single anti-aliased pixels
    palette = np.array(table, dtype=int).reshape(-1, 3)
    distance = np.full(len(values), 10 ** 9)
    for start in range(0, len(palette), 32):
        d = np.abs(values[:, None, :] - palette[None, start:start + 32, :]).max(axis=2).min(axis=1)
        distance = np.minimum(distance, d)
    picked = []
    for _ in range(count):
        worst = int(np.argmax(distance))
        if distance[worst] <= 8:
            break
        picked.append(values[worst])
        distance = np.minimum(distance, np.abs(values - values[worst]).max(axis=1))
    return [int(v) for colour in picked for v in colour]


def build(src, out, frame_ms=40, first=0, bg_colours=96):
    files = sorted(glob.glob(str(src) + "/*.png"))
    background = Image.open(files[0]).convert("RGB")       # the two desktops before anything happens
    files = files[first:] + files[:first]                  # the loop starts where a still picture says the most
    images = [Image.open(f).convert("RGB") for f in files]

    # Same picture as the one before: one longer frame
    merged, durations = [], []
    for im in images:
        if merged and im.tobytes() == merged[-1].tobytes():
            durations[-1] += frame_ms
        else:
            merged.append(im)
            durations.append(frame_ms)

    # The palette: some colours for the first picture (mostly the wallpapers' gradients), the rest for
    # whatever is drawn on it later. (Left to itself the quantizer spends nearly everything on the gradients.)
    bg = np.asarray(background)
    drawn = []
    for im in merged[:: max(1, len(merged) // 60)]:
        a = np.asarray(im)
        drawn.append(a[np.any(a != bg, axis=2)])
    drawn = np.concatenate(drawn)

    # The flat colours used most go in as they are (windows, bars, panels, key caps: both of the first
    # picture and of what is drawn later); the rest of the entries are spread over every other colour
    # that occurs, however rarely.
    exact = np.unique(np.concatenate([most_used(drawn, EXACT - 20), most_used(bg.reshape(-1, 3), 20)]), axis=0)
    unique = np.unique(drawn, axis=0)
    keep = ~(unique[:, None, :] == exact[None, :, :]).all(axis=2).any(axis=1)
    rest = np.ascontiguousarray(unique[keep])
    table = (colours(bg.reshape(-1, 3), bg_colours) + [int(v) for v in exact.reshape(-1)]
             + colours(rest, 255 - bg_colours - len(exact) - MISSED))
    table += missed(np.concatenate([bg.reshape(-1, 3), drawn]), table, MISSED)
    used = len(table) // 3
    table += table[:3] * (256 - used)                      # unused entries repeat the first colour
    palette = Image.new("P", (1, 1))
    palette.putpalette(table)

    indexed = [np.asarray(im.quantize(palette=palette, dither=Image.Dither.NONE)).copy() for im in merged]
    for a in indexed:
        a[a >= used] = 0
    assert all(int(a.max()) < TRANSPARENT for a in indexed)

    frames = []
    for i, a in enumerate(indexed):
        if i:
            a = np.where(a == indexed[i - 1], TRANSPARENT, a).astype(np.uint8)
        frame = Image.fromarray(a, "P")
        frame.putpalette(table)
        frames.append(frame)

    frames[0].save(out, save_all=True, append_images=frames[1:], duration=durations, loop=0, optimize=False,
                   disposal=1, transparency=TRANSPARENT)

    # Read it back: every frame must come out as the picture it was made from
    check = Image.open(out)
    assert check.n_frames == len(frames), (check.n_frames, len(frames))
    worst = 0
    for i, a in enumerate(indexed):
        check.seek(i)
        got = np.asarray(check.convert("RGB")).astype(int)
        want = np.asarray(merged[i]).astype(int)
        shown = np.array(table, dtype=int).reshape(-1, 3)[a]
        assert np.array_equal(got, shown), "frame %d differs after reading back" % i
        worst = max(worst, int(np.abs(shown - want).max()))
        assert check.info.get("duration") == durations[i], (i, check.info.get("duration"), durations[i])
    print(out, "frames", len(frames), "of", len(images), "seconds", sum(durations) / 1000, "largest colour error", worst)


if __name__ == "__main__":
    if len(sys.argv) < 3:
        raise SystemExit(__doc__)
    build(sys.argv[1], sys.argv[2], *[int(v) for v in sys.argv[3:6]])
