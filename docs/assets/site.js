(function () {
  "use strict";

  var script = document.currentScript;
  var ASSETS = script && script.src ? script.src.replace(/[^/]*$/, "") : "assets/";
  var PAGE_LANG = document.documentElement.lang === "ko" ? "ko" : "en";

  // === Download buttons ===
  // Point them straight at the newest release files. Without this (or when GitHub cannot be reached)
  // they open the release page.
  fetch("https://api.github.com/repos/Oh-JongJin/Clipa/releases/latest")
    .then(function (response) { return response.ok ? response.json() : null; })
    .then(function (release) {
      if (!release || !Array.isArray(release.assets)) return;
      document.querySelectorAll("a[data-asset]").forEach(function (link) {
        var suffix = "_" + link.getAttribute("data-asset") + ".zip";
        var asset = release.assets.find(function (a) { return a.name.endsWith(suffix); });
        if (asset) link.href = asset.browser_download_url;
      });
      if (!release.tag_name) return;
      document.querySelectorAll("[data-version]").forEach(function (version) {
        version.textContent = release.tag_name.replace(/^v/, "");
        if (version.parentElement.hidden) version.parentElement.hidden = false;
      });
    })
    .catch(function () {});

  var reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)");

  // === Demos ===
  // Drawn, not recorded: a simplified Windows PC and a Mac side by side, played by the small scripts below.
  // They follow the app's own rules: what is copied on one is on the other's clipboard, the other one shows
  // a notification, the menu keeps the last five, and what a password manager copies is not sent.

  var TEXT = {
    ko: {
      win: "Windows", mac: "macOS", winName: "내 PC", macName: "MacBook", notes: "메모",
      connected: function (name) { return name + " 연결됨"; },
      copiedOn: function (name) { return name + "에서 복사됨"; },
      pairTitle: function (name) { return name + "과(와) 연결"; },
      pairHint: "두 기기의 숫자가 같으면 확인", ok: "확인",
      pause: "동기화 일시정지", notify: "받을 때 알림",
      notSent: "보내지 않음", password: "비밀번호", pasteHere: "여기를 눌러 붙여넣기",
      lines: { win: ["회의는 목요일 오후 3시로 변경", "https://example.com/q3-report"], mac: ["서울시 종로구 세종대로 175", "충전기 챙기기"] },
      seed: ["https://example.com/q3-report", "주문번호 A-20391", "회의는 목요일 오후 3시로 변경", "서울시 종로구 세종대로 175"]
    },
    en: {
      win: "Windows", mac: "macOS", winName: "My PC", macName: "MacBook", notes: "Notes",
      connected: function (name) { return name + " connected"; },
      copiedOn: function (name) { return "Copied on " + name; },
      pairTitle: function (name) { return "Pair with " + name; },
      pairHint: "Same number on both? Press OK", ok: "OK",
      pause: "Pause sync", notify: "Notify on receive",
      notSent: "Not sent", password: "Password", pasteHere: "Click here to paste",
      lines: { win: ["Meeting moved to Thursday 3 pm", "https://example.com/q3-report"], mac: ["221B Baker Street, London", "Bring the charger"] },
      seed: ["https://example.com/q3-report", "Order no. A-20391", "Meeting moved to Thursday 3 pm", "221B Baker Street, London"]
    }
  };

  var CAPS = {
    win: { copy: ["Ctrl", "C"], paste: ["Ctrl", "V"] },
    mac: { copy: ["\u2318", "C"], paste: ["\u2318", "V"] }
  };
  var HISTORY_MAX = 5;

  // --- Building blocks ---
  // The app's icon: a clipboard. Filled when connected, an outline when not.
  var GLYPH = '<svg class="cg" viewBox="0 0 24 24" aria-hidden="true"><rect class="body" x="4" y="4" width="16" height="18.5" rx="3"/>' +
    '<rect class="tab" x="8" y="1.5" width="8" height="5.5" rx="1.8"/></svg>';
  var LOCK = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M6.5 11h11a1 1 0 0 1 1 1v7a1 1 0 0 1-1 1h-11a1 1 0 0 1-1-1v-7a1 1 0 0 1 1-1zM8.500 11V8a3.500 3.500 0 0 1 7 0v3"/></svg>';
  var CHECK = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M5 12.5l4.500 4.500L19 7.500"/></svg>';
  var CURSOR = '<svg class="cursor" viewBox="0 0 24 24" aria-hidden="true"><path d="M5 3l14 8.5-6.2 1.3 3.4 6.4-2.6 1.4-3.4-6.5L6 18.500z"/></svg>';

  function esc(text) {
    return text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
  }
  function other(side) { return side === "win" ? "mac" : "win"; }

  function pageTheme() {
    return window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light";
  }

  /** How big a stage is drawn (it is then scaled to its container). Narrow containers get the two computers one above the other. */
  function stageSize(root, hero) {
    var width = root.clientWidth;
    if (hero) return width < 620 ? { w: 420, h: 520, narrow: true, hero: true } : { w: 860, h: 380, narrow: false, hero: true };
    return width < 440 ? { w: 420, h: 520, narrow: true, hero: false } : { w: 560, h: 420, narrow: false, hero: false };
  }

  /** Where the two computers go on a stage of that size. */
  function layout(size) {
    var cap = 20, pad = size.narrow ? 12 : 16;
    if (size.narrow) {
      var half = (size.h - pad * 3 - cap * 2) / 2;
      return {
        win: { x: pad, y: pad + cap, w: size.w - pad * 2, h: half },
        mac: { x: pad, y: pad * 2 + cap * 2 + half, w: size.w - pad * 2, h: half }
      };
    }
    var w = (size.w - pad * 3) / 2, h = size.h - pad * 2 - cap;
    return { win: { x: pad, y: pad + cap, w: w, h: h }, mac: { x: pad * 2 + w, y: pad + cap, w: w, h: h } };
  }

  function box(r) {
    return "left:" + r.x + "px;top:" + r.y + "px;width:" + r.w + "px;height:" + r.h + "px";
  }

  function pcHtml(side, rect, text, options) {
    var lines = text.lines[side].map(function (line, i) {
      if (options.secret && side === "win" && i === 1) {
        return '<p class="ln secret" data-line="1">' + LOCK + "<b>" + text.password + "</b><span>\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022</span></p>";
      }
      return '<p class="ln" data-line="' + i + '">' + esc(line) + "</p>";
    }).join("");
    var bar = side === "win"
      ? '<div class="bar"><i class="start"></i><i class="app"></i><i class="app"></i><span class="grow"></span>' +
        '<span class="ico" data-icon>' + GLYPH + '</span><span class="clock">12:30</span></div>'
      : '<div class="bar"><i class="dot"></i><b>' + text.notes + '</b><span class="grow"></span>' +
        '<span class="ico" data-icon>' + GLYPH + '</span><span class="clock">12:30</span></div>';
    return '<div class="cap" style="left:' + rect.x + "px;top:" + (rect.y - 20) + "px;width:" + rect.w + 'px">' + text[side] + "</div>" +
      '<div class="pc ' + side + '" data-side="' + side + '" style="' + box(rect) + '">' +
      '<div class="doc"><div class="doc-bar"><span>' + text.notes + '</span></div><div class="doc-body">' + lines +
      '<p class="paste"><span data-hint="' + text.pasteHere + '"></span><i></i></p></div></div>' +
      '<div class="note"><img src="' + ASSETS + 'icon-64.png" alt="" width="26" height="26"><div><b></b><span></span></div></div>' +
      '<div class="tip"></div><div class="menu"></div>' +
      '<div class="pair"><b>' + text.pairTitle(text[other(side) + "Name"]) + '</b><strong></strong><p>' + text.pairHint +
      '</p><span class="ok">' + text.ok + "</span></div>" +
      '<div class="caps"></div>' + bar + "</div>";
  }

  /**
   * A stage: the two computers, each with a window of text, its icon, a notification, the menu, a pairing
   * card and key caps; one packet and one mouse pointer for both. Laid out at a fixed size and scaled to its container.
   */
  function buildStage(root, options) {
    var size = options.size;
    var theme = options.theme || pageTheme();
    var lang = options.lang || PAGE_LANG;
    var text = TEXT[lang];
    var rects = layout(size);
    root.style.aspectRatio = size.w + " / " + size.h;
    root.innerHTML =
      '<div class="stage' + (size.narrow ? " narrow" : "") + (options.live ? " live" : "") + '" data-theme="' + theme +
      '" style="width:' + size.w + "px;height:" + size.h + 'px">' +
      pcHtml("win", rects.win, text, options) + pcHtml("mac", rects.mac, text, options) +
      '<div class="pkt"></div>' + (options.cursor ? CURSOR : "") +
      (options.live ? '<input class="st-input" tabindex="-1" aria-hidden="true" autocomplete="off" autocapitalize="off" spellcheck="false">' : "") +
      "</div>";

    var stage = root.firstChild;
    var refs = {
      root: root, stage: stage, size: size, lang: lang, pc: {},
      pkt: stage.querySelector(".pkt"), cursor: stage.querySelector(".cursor"), input: stage.querySelector(".st-input"),
      clip: "", hist: (options.hist || []).slice(0, HISTORY_MAX)
    };
    ["win", "mac"].forEach(function (side) {
      var el = stage.querySelector('.pc[data-side="' + side + '"]');
      refs.pc[side] = {
        el: el, lines: el.querySelectorAll(".ln"), paste: el.querySelector(".paste"), icon: el.querySelector(".ico"),
        note: el.querySelector(".note"), tip: el.querySelector(".tip"), menu: el.querySelector(".menu"),
        pair: el.querySelector(".pair"), caps: el.querySelector(".caps")
      };
    });
    fit(refs);
    setConnected(refs, options.connected !== false);
    return refs;
  }

  function fit(refs) {
    refs.stage.style.transform = "scale(" + refs.root.clientWidth / refs.size.w + ")";
  }

  /** Top-left corner of an element inside the stage, in the stage's own (unscaled) pixels. */
  function place(refs, el) {
    var x = 0, y = 0;
    while (el && el !== refs.stage) {
      x += el.offsetLeft;
      y += el.offsetTop;
      el = el.offsetParent;
    }
    return { x: x, y: y };
  }

  function pointAt(refs, el, fx, fy) {
    var p = place(refs, el);
    moveCursor(refs, p.x + el.offsetWidth * (fx == null ? 0.5 : fx), p.y + el.offsetHeight * (fy == null ? 0.5 : fy));
  }
  function moveCursor(refs, x, y, instantly) {
    if (instantly) refs.cursor.style.transition = "none";
    refs.cursor.style.transform = "translate(" + x + "px," + y + "px)";
    if (instantly) { refs.cursor.getBoundingClientRect(); refs.cursor.style.transition = ""; } // (an SVG element has no offsetWidth)
  }

  /** Plays a one-shot CSS animation again from its start. */
  function again(el, name) {
    el.classList.remove(name);
    void el.offsetWidth;
    el.classList.add(name);
  }

  function setConnected(refs, on) {
    refs.connected = on;
    refs.pc.win.icon.classList.toggle("off", !on);
    refs.pc.mac.icon.classList.toggle("off", !on);
  }

  function selectLine(refs, side, index) {
    refs.pc[side].lines.forEach(function (line, i) { line.classList.toggle("sel", i === index); });
  }

  /** The newest first, each text once, five at most: the app's own history rule. */
  function remember(refs, text) {
    refs.clip = text;
    refs.hist = [text].concat(refs.hist.filter(function (t) { return t !== text; })).slice(0, HISTORY_MAX);
    ["win", "mac"].forEach(function (side) {
      if (refs.pc[side].menu.classList.contains("open")) renderMenu(refs, side);
    });
  }

  function copyLine(refs, side, index) {
    var line = refs.pc[side].lines[index];
    again(line, "hit");
    remember(refs, line.textContent);
    return line.textContent;
  }

  function showCaps(refs, side, caps) {
    var el = refs.pc[side].caps;
    if (!caps) { el.classList.remove("show", "down"); return; }
    el.innerHTML = caps.map(function (cap) { return "<kbd>" + cap + "</kbd>"; }).join("<em>+</em>");
    el.classList.remove("down");
    el.classList.add("show");
  }

  function centre(refs, el) {
    var p = place(refs, el);
    return { x: p.x + el.offsetWidth / 2, y: p.y + el.offsetHeight / 2 };
  }

  /** The packet leaves the icon of one computer for the icon of the other. land() ends the trip about half a second later. */
  function fly(refs, from) {
    var a = centre(refs, refs.pc[from].icon), b = centre(refs, refs.pc[other(from)].icon);
    refs.pkt.style.transition = "none";
    refs.pkt.style.transform = "translate(" + a.x + "px," + a.y + "px)";
    void refs.pkt.offsetWidth;
    refs.pkt.style.transition = "";
    refs.pkt.classList.add("fly");
    refs.pkt.style.transform = "translate(" + b.x + "px," + b.y + "px)";
    again(refs.pc[from].icon, "pulse");
  }
  function land(refs, from) {
    refs.pkt.classList.remove("fly");
    again(refs.pc[other(from)].icon, "pulse");
  }

  /** The notification on the computer that received: where it came from, and a one-line preview. */
  function notify(refs, side, text) {
    var note = refs.pc[side].note;
    if (text == null) { note.classList.remove("show"); return; }
    note.querySelector("b").textContent = TEXT[refs.lang].copiedOn(TEXT[refs.lang][other(side) + "Name"]);
    note.querySelector("span").textContent = text;
    note.classList.add("show");
  }

  function tip(refs, side, html) {
    var el = refs.pc[side].tip;
    if (html == null) { el.classList.remove("show"); return; }
    el.innerHTML = html;
    el.classList.add("show");
  }

  function focusPaste(refs, side) {
    refs.pc.win.paste.classList.toggle("focus", side === "win");
    refs.pc.mac.paste.classList.toggle("focus", side === "mac");
  }
  function paste(refs, side) {
    var line = refs.pc[side].paste;
    focusPaste(refs, side);
    line.firstChild.textContent = refs.clip;
    again(line, "got");
  }

  function renderMenu(refs, side) {
    var text = TEXT[refs.lang];
    var status = refs.connected ? "\u25CF " + text.connected(text[other(side) + "Name"]) : "\u25CB " + text[other(side) + "Name"];
    refs.pc[side].menu.innerHTML = '<div class="m-status">' + status + "</div>" +
      (refs.hist.length ? '<div class="m-sep"></div>' : "") +
      refs.hist.map(function (item, i) {
        return '<div class="m-row pick" data-pick="' + i + '"><u>' + (i + 1) + "</u><span>" + esc(item) + "</span></div>";
      }).join("") +
      '<div class="m-sep foot"></div><div class="m-row dim">' + text.pause + '</div><div class="m-row dim">' + text.notify + "</div>";
  }
  function menuOpen(refs, side) { return refs.pc[side].menu.classList.contains("open"); }
  function openMenu(refs, side, open) {
    if (open) renderMenu(refs, side);
    refs.pc[side].menu.classList.toggle("open", open);
    refs.pc[side].icon.classList.toggle("on", open);
    refs.pc[side].el.classList.toggle("menu-open", open);
  }
  function menuRows(refs, side) { return refs.pc[side].menu.querySelectorAll(".m-row.pick"); }

  function showPair(refs, code) {
    ["win", "mac"].forEach(function (side) {
      var card = refs.pc[side].pair;
      if (code == null) { card.classList.remove("show"); return; }
      card.querySelector("strong").textContent = code;
      card.querySelector(".ok").classList.remove("done");
      card.classList.add("show");
    });
  }

  async function click(refs, step) {
    refs.cursor.classList.add("down");
    await step(130);
    refs.cursor.classList.remove("down");
  }

  // --- The moves the scenes are made of ---

  /** Select a line and press the copy keys. */
  async function doCopy(refs, step, side, index) {
    selectLine(refs, side, index);
    await step(280);
    showCaps(refs, side, CAPS[side].copy);
    await step(340);
    refs.pc[side].caps.classList.add("down");
    var text = copyLine(refs, side, index);
    await step(280);
    showCaps(refs, side, null);
    return text;
  }

  /** The text crosses over and the other computer says so. */
  async function doSend(refs, step, from, text) {
    fly(refs, from);
    await step(540);
    land(refs, from);
    notify(refs, other(from), text);
  }

  /** Press the paste keys in the empty line. */
  async function doPaste(refs, step, side) {
    focusPaste(refs, side);
    await step(300);
    showCaps(refs, side, CAPS[side].paste);
    await step(340);
    refs.pc[side].caps.classList.add("down");
    paste(refs, side);
    await step(300);
    showCaps(refs, side, null);
  }

  // --- Scenes ---
  // setup(root, poster) builds the stage (poster: the still picture shown without motion);
  // play(refs, step) runs once through; the player repeats it while the demo is on screen.

  function sizeFor(root) { return stageSize(root, root.hasAttribute("data-live")); }

  var round = 0;
  var SCENES = {
    // Copy on one computer, paste on the other. Every other round goes the other way.
    copy: {
      setup: function (root, poster) {
        var refs = buildStage(root, { size: sizeFor(root), cursor: true });
        if (poster) {
          selectLine(refs, "win", 0);
          remember(refs, refs.pc.win.lines[0].textContent);
          notify(refs, "mac", refs.clip);
          paste(refs, "mac");
          pointAt(refs, refs.pc.mac.paste, 0.72, 0.7);
        } else {
          moveCursor(refs, refs.size.w * 0.5, refs.size.h * 0.8, true);
        }
        return refs;
      },
      play: async function (refs, step) {
        var from = round % 2 === 0 ? "win" : "mac", to = other(from);
        var index = (round >> 1) % 2;
        round++;
        await step(600);
        pointAt(refs, refs.pc[from].lines[index], 0.42, 0.6);
        await step(760);
        await click(refs, step);
        var text = await doCopy(refs, step, from, index);
        await doSend(refs, step, from, text);
        await step(520);
        pointAt(refs, refs.pc[to].paste, 0.34, 0.6);
        await step(760);
        await click(refs, step);
        await doPaste(refs, step, to);
        await step(1900);
        notify(refs, to, null);
        await step(500);
      }
    },

    // The menu behind the icon keeps the last five. A number key puts one back on both clipboards.
    history: {
      setup: function (root, poster) {
        var refs = buildStage(root, { size: sizeFor(root), cursor: true, hist: TEXT[PAGE_LANG].seed });
        if (poster) {
          openMenu(refs, "win", true);
          menuRows(refs, "win")[1].classList.add("sel");
          showCaps(refs, "win", ["2"]);
          pointAt(refs, refs.pc.win.icon, 0.5, 0.6);
        } else {
          moveCursor(refs, refs.size.w * 0.3, refs.size.h * 0.62, true);
        }
        return refs;
      },
      play: async function (refs, step) {
        var index = [1, 3, 2][round++ % 3];
        await step(600);
        pointAt(refs, refs.pc.win.icon, 0.5, 0.6);
        await step(760);
        await click(refs, step);
        openMenu(refs, "win", true);
        await step(950);
        showCaps(refs, "win", [String(index + 1)]);
        await step(360);
        refs.pc.win.caps.classList.add("down");
        menuRows(refs, "win")[index].classList.add("sel", "hit");
        var text = refs.hist[index];
        await step(330);
        openMenu(refs, "win", false);
        showCaps(refs, "win", null);
        remember(refs, text);
        await step(160);
        await doSend(refs, step, "win", text);
        await step(520);
        pointAt(refs, refs.pc.mac.paste, 0.34, 0.6);
        await step(760);
        await click(refs, step);
        await doPaste(refs, step, "mac");
        await step(1800);
        notify(refs, "mac", null);
        await step(500);
      }
    },

    // Pairing, once: the same six digits on both screens, OK on both
    pair: {
      setup: function (root, poster) {
        var refs = buildStage(root, { size: sizeFor(root), cursor: true, connected: false });
        if (poster) { showPair(refs, "483 921"); pointAt(refs, refs.pc.win.pair.querySelector(".ok"), 0.6, 0.7); }
        else moveCursor(refs, refs.size.w * 0.5, refs.size.h * 0.86, true);
        return refs;
      },
      play: async function (refs, step) {
        var text = TEXT[refs.lang];
        var code = ["483 921", "207 465", "915 038"][round++ % 3];
        await step(700);
        showPair(refs, code);
        await step(1300);
        var sides = ["win", "mac"];
        for (var i = 0; i < sides.length; i++) {
          var ok = refs.pc[sides[i]].pair.querySelector(".ok");
          pointAt(refs, ok, 0.6, 0.7);
          await step(720);
          await click(refs, step);
          ok.classList.add("done");
          await step(420);
        }
        showPair(refs, null);
        await step(260);
        setConnected(refs, true);
        again(refs.pc.win.icon, "pulse");
        again(refs.pc.mac.icon, "pulse");
        tip(refs, "win", CHECK + text.connected(text.macName));
        tip(refs, "mac", CHECK + text.connected(text.winName));
        moveCursor(refs, refs.size.w * 0.5, refs.size.h * 0.86);
        await step(2300);
        tip(refs, "win", null);
        tip(refs, "mac", null);
        await step(500);
      }
    },

    // What a password manager copies stays on the computer it was copied on. Ordinary text is sent as always.
    secret: {
      setup: function (root, poster) {
        var refs = buildStage(root, { size: sizeFor(root), cursor: true, secret: true });
        if (poster) {
          selectLine(refs, "win", 1);
          tip(refs, "win", LOCK + TEXT[refs.lang].notSent);
          pointAt(refs, refs.pc.win.lines[1], 0.6, 0.6);
        } else {
          moveCursor(refs, refs.size.w * 0.5, refs.size.h * 0.8, true);
        }
        return refs;
      },
      play: async function (refs, step) {
        await step(600);
        pointAt(refs, refs.pc.win.lines[1], 0.5, 0.6);
        await step(760);
        await click(refs, step);
        selectLine(refs, "win", 1);
        await step(280);
        showCaps(refs, "win", CAPS.win.copy);
        await step(340);
        refs.pc.win.caps.classList.add("down");
        again(refs.pc.win.lines[1], "hit");
        await step(280);
        showCaps(refs, "win", null);
        again(refs.pc.win.icon, "shake");
        tip(refs, "win", LOCK + TEXT[refs.lang].notSent);
        await step(2000);
        tip(refs, "win", null);
        await step(400);
        pointAt(refs, refs.pc.win.lines[0], 0.42, 0.6);
        await step(700);
        await click(refs, step);
        var text = await doCopy(refs, step, "win", 0);
        await doSend(refs, step, "win", text);
        await step(2000);
        notify(refs, "mac", null);
        await step(500);
      }
    }
  };

  // --- Player ---
  // Plays the scene pick() names, again and again while the demo is on screen. Shows the scene's still
  // picture until then, and always with "reduce motion".
  var STOPPED = {};
  function Player(root, pick, onRound) {
    var token = null, held = false, onScreen = false;
    var refs = SCENES[pick()].setup(root, true);
    var narrow = refs.size.narrow;

    function still() { refs = SCENES[pick()].setup(root, true); narrow = refs.size.narrow; }

    async function run() {
      var mine = token = {};
      function step(ms) {
        return new Promise(function (resolve, reject) {
          setTimeout(function () { if (token === mine) resolve(); else reject(STOPPED); }, ms);
        });
      }
      try {
        while (token === mine) {
          var scene = SCENES[pick()];
          refs = scene.setup(root, false);
          narrow = refs.size.narrow;
          await scene.play(refs, step);
          if (onRound) onRound();
        }
      } catch (error) {
        if (error !== STOPPED) throw error;
      }
    }

    function update() {
      var play = onScreen && !held && !reduceMotion.matches && !document.hidden;
      if (play && !token) run();
      else if (!play && token) token = null;
    }
    function restart() { token = null; if (!held) { still(); update(); } }

    function resized() {
      if (held) return;
      // A stage is drawn for a narrow or a wide container: crossing over means drawing it again
      if (stageSize(root, refs.size.hero).narrow !== narrow) restart();
      else fit(refs);
    }
    if ("ResizeObserver" in window) new ResizeObserver(resized).observe(root);
    else window.addEventListener("resize", resized);

    if ("IntersectionObserver" in window) {
      new IntersectionObserver(function (entries) {
        onScreen = entries[entries.length - 1].isIntersecting;
        update();
      }, { threshold: 0.35 }).observe(root);
    } else {
      onScreen = true;
      update();
    }
    document.addEventListener("visibilitychange", update);
    if (reduceMotion.addEventListener) reduceMotion.addEventListener("change", restart);

    return {
      restart: restart,
      hold: function () { held = true; token = null; },
      release: function () { held = false; still(); update(); }
    };
  }

  // --- The tour: one stage, the visitor (or time) picks what it shows ---
  document.querySelectorAll("[data-tour]").forEach(function (tour) {
    var buttons = Array.prototype.slice.call(tour.querySelectorAll("[data-scene]"));
    var stage = tour.querySelector(".demo");
    var current = 0, pinned = false;

    function show(index) {
      current = index;
      buttons.forEach(function (button, i) { button.setAttribute("aria-pressed", i === index ? "true" : "false"); });
    }
    var player = Player(stage, function () { return buttons[current].getAttribute("data-scene"); }, function () {
      if (!pinned) show((current + 1) % buttons.length); // the next one, unless the visitor chose this one
    });
    buttons.forEach(function (button, index) {
      button.addEventListener("click", function () {
        pinned = true;
        show(index);
        player.restart();
      });
    });
    show(0);
  });

  // --- The hero: plays by itself until the visitor takes over, then it is theirs to use ---
  // Click a line: it is copied, crosses over, and the other computer shows the notification.
  // Click an empty line: the clipboard is pasted. Click an icon: its menu, where 1-5 pick from the history.
  document.querySelectorAll("[data-live]").forEach(function (root) {
    var player = Player(root, function () { return "copy"; });
    var refs = null, idle = 0, fading = { win: 0, mac: 0 };
    var finePointer = window.matchMedia("(hover: hover) and (pointer: fine)");

    function wait(ms) {
      var mine = refs;
      return new Promise(function (resolve, reject) {
        setTimeout(function () { if (refs === mine) resolve(); else reject(STOPPED); }, ms);
      });
    }
    function run(action) {
      action().catch(function (error) { if (error !== STOPPED) throw error; });
    }
    function touch() {
      clearTimeout(idle);
      idle = setTimeout(leave, 25000);
    }
    function enter() {
      player.hold();
      refs = buildStage(root, { size: stageSize(root, true), live: true });
      refs.input.addEventListener("keydown", onKey);
    }
    function leave() {
      clearTimeout(fading.win);
      clearTimeout(fading.mac);
      refs = null;
      player.release();
    }
    function focus() {
      // Not on touch screens: the on-screen keyboard would cover the stage
      if (finePointer.matches) refs.input.focus({ preventScroll: true });
    }
    function closeMenus() {
      openMenu(refs, "win", false);
      openMenu(refs, "mac", false);
    }

    /** The text is on its way: packet, then the notification on the other computer (which fades by itself). */
    async function send(from, text) {
      var to = other(from), mine = refs;
      fly(refs, from);
      await wait(540);
      land(refs, from);
      notify(refs, to, text);
      clearTimeout(fading[to]);
      fading[to] = setTimeout(function () { if (refs === mine) notify(refs, to, null); }, 4200);
    }
    async function copy(side, index) {
      selectLine(refs, "win", side === "win" ? index : -1);
      selectLine(refs, "mac", side === "mac" ? index : -1);
      showCaps(refs, side, CAPS[side].copy);
      await wait(150);
      refs.pc[side].caps.classList.add("down");
      var text = copyLine(refs, side, index);
      await wait(280);
      showCaps(refs, side, null);
      await send(side, text);
    }
    async function pasteInto(side) {
      focusPaste(refs, side);
      if (!refs.clip) return;
      showCaps(refs, side, CAPS[side].paste);
      await wait(150);
      refs.pc[side].caps.classList.add("down");
      paste(refs, side);
      await wait(300);
      showCaps(refs, side, null);
    }
    /** Picking from the history is a copy like any other: it goes to the other computer too. */
    async function pick(side, index) {
      var row = menuRows(refs, side)[index];
      if (!row) return;
      var text = refs.hist[index];
      row.classList.add("hit");
      await wait(170);
      closeMenus();
      remember(refs, text);
      await send(side, text);
    }

    function onKey(event) {
      touch();
      var side = menuOpen(refs, "win") ? "win" : menuOpen(refs, "mac") ? "mac" : null;
      if (!side) return;
      if (event.key === "Escape") closeMenus();
      else if (/^[1-5]$/.test(event.key)) run(function () { return pick(side, Number(event.key) - 1); });
      else return;
      event.preventDefault();
    }

    root.addEventListener("click", function (event) {
      if (!refs) { enter(); touch(); focus(); return; } // the first click takes over
      touch();
      var target = event.target;
      var pc = target.closest(".pc");
      var side = pc ? pc.getAttribute("data-side") : null;
      var line = target.closest(".ln"), row = target.closest(".m-row.pick");
      if (side && target.closest("[data-icon]")) {
        var open = !menuOpen(refs, side);
        closeMenus();
        openMenu(refs, side, open);
      } else if (side && row) {
        run(function () { return pick(side, Number(row.getAttribute("data-pick"))); });
      } else if (target.closest(".menu")) {
        // the other rows of the menu do nothing here
      } else {
        closeMenus(); // a click outside closes it, as in the app
        if (side && line && !line.classList.contains("secret")) {
          run(function () { return copy(side, Number(line.getAttribute("data-line"))); });
        } else if (side && target.closest(".paste")) {
          run(function () { return pasteInto(side); });
        }
      }
      focus();
    });
    if ("ResizeObserver" in window) new ResizeObserver(function () {
      if (!refs) return;
      if (stageSize(root, true).narrow !== refs.size.narrow) { enter(); } else fit(refs);
    }).observe(root);
  });

  // --- Install: show the visitor's own system first ---
  document.querySelectorAll("[data-tabs]").forEach(function (tabs) {
    var buttons = Array.prototype.slice.call(tabs.querySelectorAll("[role=tab]"));
    function select(index) {
      buttons.forEach(function (button, i) {
        button.setAttribute("aria-selected", i === index ? "true" : "false");
        button.tabIndex = i === index ? 0 : -1;
        document.getElementById(button.getAttribute("aria-controls")).hidden = i !== index;
      });
    }
    buttons.forEach(function (button, index) {
      button.addEventListener("click", function () { select(index); });
      button.addEventListener("keydown", function (event) {
        if (event.key !== "ArrowLeft" && event.key !== "ArrowRight") return;
        var next = (index + (event.key === "ArrowRight" ? 1 : buttons.length - 1)) % buttons.length;
        select(next);
        buttons[next].focus();
      });
    });
    tabs.hidden = false;
    select(/Mac|iPhone|iPad/.test(navigator.platform || navigator.userAgent) ? 1 : 0);
  });
})();
