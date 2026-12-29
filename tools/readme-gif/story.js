// The README demo: one storyboard on one stage, driven by a manual clock so every frame is exact.
(function () {
  "use strict";
  var C = window.__C;
  var now = 0, timers = [], finished = false;

  function step(ms) {
    return new Promise(function (resolve) { timers.push({ at: now + ms, resolve: resolve }); });
  }

  // CSS transitions and animations are paused and moved by hand, one frame at a time
  var seen = new Map();
  function moveAnimations(dt) {
    document.getAnimations().forEach(function (a) {
      if (!seen.has(a)) { a.pause(); a.currentTime = 0; seen.set(a, 0); return; }
      var t = seen.get(a) + dt;
      var end = a.effect.getComputedTiming().endTime;
      if (t >= end) { seen.delete(a); a.finish(); }
      else { a.currentTime = t; seen.set(a, t); }
    });
  }

  window.__advance = async function (dt) {
    now += dt;
    for (;;) {
      var due = timers.filter(function (t) { return t.at <= now + 0.001; });
      if (!due.length) break;
      timers = timers.filter(function (t) { return t.at > now + 0.001; });
      due.sort(function (a, b) { return a.at - b.at; }).forEach(function (t) { t.resolve(); });
      await new Promise(function (r) { setTimeout(r, 0); });
    }
    moveAnimations(dt);
    await new Promise(function (r) { requestAnimationFrame(function () { requestAnimationFrame(r); }); });
    return finished;
  };

  var root = document.getElementById("root");
  var lang = document.documentElement.lang === "ko" ? "ko" : "en";
  // Two texts are in the history already, so the menu of the third part has something to pick from
  var seed = C.TEXT[lang].seed;
  var refs = C.buildStage(root, { size: { w: 860, h: 380, narrow: false, hero: true }, cursor: true, theme: "light", hist: [seed[1], seed[0]] });
  var PARK = { x: 430, y: 318 };
  C.moveCursor(refs, PARK.x, PARK.y, true);

  /** Copy a line on one computer, paste it on the other. */
  async function across(from, index) {
    var to = from === "win" ? "mac" : "win";
    C.pointAt(refs, refs.pc[from].lines[index], 0.42, 0.6);
    await step(760);
    await C.click(refs, step);
    var text = await C.doCopy(refs, step, from, index);
    await C.doSend(refs, step, from, text);
    await step(480);
    C.pointAt(refs, refs.pc[to].paste, 0.34, 0.6);
    await step(760);
    await C.click(refs, step);
    await C.doPaste(refs, step, to);
    await step(1560);
    C.notify(refs, to, null);
    await step(400);
  }

  async function story() {
    await step(600);
    // 1. Windows to the Mac
    await across("win", 0);
    // 2. The Mac to Windows
    await across("mac", 0);

    // 3. The menu on Windows: the history, picked with a number key, pasted on the Mac
    C.pointAt(refs, refs.pc.win.icon, 0.5, 0.6);
    await step(760);
    await C.click(refs, step);
    C.openMenu(refs, "win", true);
    await step(1000);
    C.showCaps(refs, "win", ["3"]);
    await step(360);
    refs.pc.win.caps.classList.add("down");
    C.menuRows(refs, "win")[2].classList.add("sel", "hit");
    var text = refs.hist[2];
    await step(330);
    C.openMenu(refs, "win", false);
    C.showCaps(refs, "win", null);
    C.remember(refs, text);
    await step(160);
    await C.doSend(refs, step, "win", text);
    await step(480);
    C.pointAt(refs, refs.pc.mac.paste, 0.34, 0.6);
    await step(760);
    await C.click(refs, step);
    await C.doPaste(refs, step, "mac");
    await step(1560);
    C.notify(refs, "mac", null);
    await step(300);

    // Back to how it began, so the loop closes without a jump
    C.selectLine(refs, "win", -1);
    C.selectLine(refs, "mac", -1);
    C.focusPaste(refs, null);
    refs.pc.win.paste.firstChild.textContent = "";
    refs.pc.mac.paste.firstChild.textContent = "";
    C.moveCursor(refs, PARK.x, PARK.y);
    await step(700);
    finished = true;
  }
  story();
})();
