// Scrinium page viewer (UI-3). Called from PdfPageView through InvokeScript (see PdfPageScript.cs);
// answers through invokeCSharpAction, which Avalonia.Controls.WebView provides.
//
// Messages to the app: "ready" (pdf.js loaded), "rendered", "error:<text>", "key:<name>" (a viewer key:
// a KeyboardEvent.key value, or Shift+F3, Control+Plus, Control+Minus, Control+0, Control+F,
// Control+WheelUp, Control+WheelDown), "info:<json>" (UI-18: the page was drawn; see PageInfoMessage.cs),
// "pointer" (UI-38: the page was pressed),
// "asset:<id>:<kind>:<filename>" (VIEW-1: pdf.js wants an optional file; answered by assetLoaded or
// assetFailed).
//
// UI-18 / VIEW-2: each page is drawn the way the app's view says (zoom or fit, an extra rotation, the
// words find marks, the OCR tint), with pdf.js's text layer over the canvas so its text can be
// selected and copied. A page whose text uses the glyphless OCR font is an OCR page.
"use strict";

(() => {
  // Chosen once per page load (DOCK-1): the docking check reads it to tell whether moving a tab
  // loaded the page again.
  window.scriniumLoadId = Date.now().toString(36) + "-" + Math.random().toString(36).slice(2, 10);

  const navigationKeys = new Set(["ArrowLeft", "ArrowRight", "PageUp", "PageDown", "Home", "End", "Escape"]);
  const resizeDelayMs = 100;
  const wheelDelayMs = 80;

  // 100% is the printed size: pdf.js draws 1 PDF point as 1 CSS pixel at scale 1.
  const cssUnitsPerPoint = 96 / 72;

  // The font OcrTextLayer (Scrinium.Ingestion) writes the recognized words in.
  const ocrFontPattern = /GlyphLessFont/i;
  const ocrFontBytes = new TextEncoder().encode("/GlyphLessFont");

  const defaultView = { fit: "width", percent: 100, rotation: 0, marks: [], showOcrText: false, seq: 0 };

  let pdfjs = null;
  let currentPage = null;
  let currentText = null;
  let currentIsOcr = false;
  let view = defaultView;

  // The loading task of the shown (or loading) PDF; destroying it frees the document (pdf.js 6 has
  // no destroy() on the document itself).
  let currentTask = null;
  let renderTask = null;
  let textLayer = null;
  let generation = 0;
  let resizeTimer = 0;
  let lastWheel = 0;
  let shownPercent = 100;
  let drawnScale = 0;
  let scrollbarSize = -1;
  let markCount = 0;
  // For checks: the rotation of the page as last drawn (null before), and how many draws are running.
  let drawnRotation = null;
  let busy = 0;

  // pdf.js's optional files (wasm decoders, standard fonts, CMaps), asked for from the app because
  // this page can't fetch anything. Promises by "<kind>/<filename>", kept for the life of the page so
  // each file crosses at most once; a failed one is dropped so the next page asks again.
  const assets = new Map();
  const pendingAssets = new Map();
  let nextAssetId = 0;

  function requestAsset(kind, filename) {
    const key = kind + "/" + filename;
    let promise = assets.get(key);
    if (!promise) {
      const id = ++nextAssetId;
      promise = new Promise((resolve, reject) => pendingAssets.set(id, { resolve, reject, key }));
      assets.set(key, promise);
      post("asset:" + id + ":" + kind + ":" + filename);
    }

    return promise;
  }

  // Passed to getDocument as BinaryDataFactory. pdf.js creates it with its URL options (unused here)
  // and calls fetch({ kind, filename }) from its worker code, expecting a Uint8Array.
  class AppBinaryDataFactory {
    async fetch({ kind, filename }) {
      return requestAsset(kind, filename);
    }
  }

  function post(message) {
    if (typeof invokeCSharpAction === "function") {
      invokeCSharpAction(message);
    }
  }

  function pageBox() { return document.getElementById("page"); }

  function canvas() { return document.getElementById("canvas"); }

  function textBox() { return document.getElementById("text"); }

  function messageBox() { return document.getElementById("message"); }

  function setMessage(text) {
    messageBox().textContent = text;
    messageBox().style.display = text ? "block" : "none";
    pageBox().style.display = text ? "none" : "block";
  }

  function readView(value) {
    if (!value || typeof value !== "object") {
      return defaultView;
    }

    const rotation = [0, 90, 180, 270].includes(value.rotation) ? value.rotation : 0;
    const percent = Number.isFinite(value.percent) && value.percent > 0 ? value.percent : 100;
    const fit = value.fit === "width" || value.fit === "page" ? value.fit : "none";
    const marks = Array.isArray(value.marks) ? value.marks.filter((m) => typeof m === "string") : [];
    return { fit, percent, rotation, marks, showOcrText: value.showOcrText === true, seq: Number(value.seq) || 0 };
  }

  async function forget() {
    if (renderTask) {
      renderTask.cancel();
      renderTask = null;
    }

    if (textLayer) {
      textLayer.cancel();
      textLayer = null;
    }

    textBox().replaceChildren();
    currentPage = null;
    currentText = null;
    currentIsOcr = false;
    markCount = 0;
    drawnRotation = null;
    if (currentTask) {
      const old = currentTask;
      currentTask = null;
      await old.destroy();
    }
  }

  function toBytes(base64) {
    const binary = atob(base64);
    const bytes = new Uint8Array(binary.length);
    for (let i = 0; i < binary.length; i++) {
      bytes[i] = binary.charCodeAt(i);
    }

    return bytes;
  }

  function contains(bytes, needle) {
    outer: for (let i = 0; i + needle.length <= bytes.length; i++) {
      for (let j = 0; j < needle.length; j++) {
        if (bytes[i + j] !== needle[j]) {
          continue outer;
        }
      }

      return true;
    }

    return false;
  }

  // The page's text is OCR text when one of its fonts is the glyphless OCR font.
  function usesOcrFont(page, text) {
    const names = new Set(text.items.map((item) => item.fontName).filter(Boolean));
    for (const name of names) {
      try {
        if (page.commonObjs.has(name) && ocrFontPattern.test(page.commonObjs.get(name).name || "")) {
          return true;
        }
      } catch {
        // Not loaded: the bytes decide.
      }
    }

    return false;
  }

  function rotation() {
    return ((currentPage.rotate || 0) + view.rotation) % 360;
  }

  // The width of a scrollbar, measured once on a hidden box that always shows one.
  function scrollbarWidth() {
    if (scrollbarSize < 0) {
      const probe = document.createElement("div");
      probe.style.cssText = "position:absolute;top:-200px;width:100px;height:100px;overflow:scroll;visibility:hidden";
      document.body.appendChild(probe);
      scrollbarSize = probe.offsetWidth - probe.clientWidth;
      probe.remove();
    }

    return scrollbarSize;
  }

  // The scale for the view: fit the pane's width, the whole page, or a zoom level. The width leaves
  // room for the vertical scrollbar even before it shows (UI-18a): html keeps a gutter for it, but
  // WebView2 can report the full width until the scrollbar has appeared.
  function scaleFor(page) {
    const base = page.getViewport({ scale: 1, rotation: rotation() });
    const root = document.documentElement;
    const width = Math.max(Math.min(root.clientWidth, window.innerWidth - scrollbarWidth()), 1);
    const height = Math.max(root.clientHeight, 1);
    if (view.fit === "width") {
      return width / base.width;
    }

    if (view.fit === "page") {
      return Math.min(width / base.width, height / base.height);
    }

    return (view.percent / 100) * cssUnitsPerPoint;
  }

  // Draws the current page as the view says, sharp on high-DPI screens, then its text layer.
  async function draw(myGeneration, scrollToMark) {
    busy++;
    try {
      await drawPage(myGeneration, scrollToMark);
    } finally {
      busy--;
    }
  }

  async function drawPage(myGeneration, scrollToMark) {
    if (!currentPage) {
      return;
    }

    if (renderTask) {
      renderTask.cancel();
    }

    const target = canvas();
    const ratio = window.devicePixelRatio || 1;
    const scale = scaleFor(currentPage);
    const cssViewport = currentPage.getViewport({ scale, rotation: rotation() });
    const viewport = currentPage.getViewport({ scale: scale * ratio, rotation: rotation() });
    target.width = Math.floor(viewport.width);
    target.height = Math.floor(viewport.height);
    const box = pageBox();
    box.style.width = Math.floor(cssViewport.width) + "px";
    box.style.height = Math.floor(cssViewport.height) + "px";
    target.style.width = Math.floor(cssViewport.width) + "px";
    target.style.height = Math.floor(cssViewport.height) + "px";
    shownPercent = Math.max(1, Math.round((scale / cssUnitsPerPoint) * 100));
    drawnScale = scale;

    const task = currentPage.render({ canvas: target, viewport });
    renderTask = task;
    try {
      await task.promise;
    } catch (e) {
      if (e && e.name === "RenderingCancelledException") {
        return;
      }

      throw e;
    } finally {
      if (renderTask === task) {
        renderTask = null;
      }
    }

    if (myGeneration !== generation) {
      return;
    }

    await drawText(myGeneration, cssViewport, scale, scrollToMark);
    if (myGeneration === generation) {
      post("rendered");
    }
  }

  // The text layer: pdf.js's TextLayer with the rules from pdf_viewer.css (viewer.html), so the
  // invisible OCR words (and any other text) can be selected, copied and marked.
  async function drawText(myGeneration, cssViewport, scale, scrollToMark) {
    if (textLayer) {
      textLayer.cancel();
      textLayer = null;
    }

    const container = textBox();
    container.replaceChildren();
    container.style.setProperty("--total-scale-factor", String(scale));
    container.style.setProperty("--scale-factor", String(scale));
    container.style.setProperty("--scale-round-x", "1px");
    container.style.setProperty("--scale-round-y", "1px");
    if (!currentText) {
      return;
    }

    const layer = new pdfjs.TextLayer({ textContentSource: currentText, container, viewport: cssViewport });
    textLayer = layer;
    try {
      await layer.render();
    } catch (e) {
      if (e && e.name === "AbortException") {
        return;
      }

      throw e;
    }

    if (myGeneration !== generation || textLayer !== layer) {
      return;
    }

    markCount = mark(layer);
    applyTint();
    if (scrollToMark) {
      const first = container.querySelector(".mark");
      if (first) {
        first.scrollIntoView({ block: "center", inline: "nearest" });
      }
    }

    report();
  }

  function report() {
    drawnRotation = view.rotation;
    const hasText = !!currentText && currentText.items.some((item) => typeof item.str === "string" && item.str.trim().length > 0);
    post("info:" + JSON.stringify({ seq: view.seq, percent: shownPercent, hasText, isOcr: currentIsOcr, marks: markCount }));
  }

  function applyTint() {
    document.body.classList.toggle("ocrTint", view.showOcrText && currentIsOcr);
  }

  // Case- and accent-insensitive: "É" and "e" are the same letter; runs of white space are one space.
  function fold(text) {
    return text.normalize("NFKD").replace(/\p{M}/gu, "").toLowerCase();
  }

  function foldTerm(term) {
    return fold(term).replace(/\s+/g, " ").trim();
  }

  // Marks every place the view's terms occur in the text layer; returns how many places. The layer's
  // spans are read as one text (a line break counts as a space), so a phrase can cross spans.
  function mark(layer) {
    const terms = view.marks.map(foldTerm).filter((t) => t.length > 0);
    const divs = layer.textDivs || [];
    if (terms.length === 0 || divs.length === 0) {
      return 0;
    }

    const items = currentText.items.filter((item) => typeof item.str === "string");
    const lineEnds = items.length === divs.length ? items.map((item) => !!item.hasEOL) : null;
    const chars = [];
    const map = [];
    const originals = divs.map((div) => div.textContent || "");
    const push = (c, where) => {
      if (/\s/.test(c)) {
        if (chars.length === 0 || chars[chars.length - 1] === " ") {
          return;
        }

        chars.push(" ");
        map.push(where);
        return;
      }

      chars.push(c);
      map.push(where);
    };
    originals.forEach((text, d) => {
      Array.from(text).forEach((ch, offset) => {
        for (const c of fold(ch)) {
          push(c, { d, offset });
        }
      });
      if (lineEnds && lineEnds[d]) {
        push(" ", null);
      }
    });

    const haystack = chars.join("");
    const ranges = [];
    for (const term of terms) {
      for (let at = haystack.indexOf(term); at >= 0; at = haystack.indexOf(term, at + term.length)) {
        ranges.push([at, at + term.length]);
      }
    }

    if (ranges.length === 0) {
      return 0;
    }

    // Per span, the character ranges to wrap.
    const perDiv = new Map();
    for (const [start, end] of ranges) {
      const spans = new Map();
      for (let p = start; p < end; p++) {
        const where = map[p];
        if (!where) {
          continue;
        }

        const span = spans.get(where.d) || { from: where.offset, to: where.offset };
        span.from = Math.min(span.from, where.offset);
        span.to = Math.max(span.to, where.offset);
        spans.set(where.d, span);
      }

      for (const [d, span] of spans) {
        const list = perDiv.get(d) || [];
        list.push(span);
        perDiv.set(d, list);
      }
    }

    for (const [d, list] of perDiv) {
      const chars = Array.from(originals[d]);
      list.sort((a, b) => a.from - b.from);
      const parts = [];
      let next = 0;
      for (const { from, to } of list) {
        if (to < next) {
          continue;
        }

        const start = Math.max(from, next);
        if (start > next) {
          parts.push(document.createTextNode(chars.slice(next, start).join("")));
        }

        const highlight = document.createElement("span");
        highlight.className = "mark";
        highlight.textContent = chars.slice(start, to + 1).join("");
        parts.push(highlight);
        next = to + 1;
      }

      if (next < chars.length) {
        parts.push(document.createTextNode(chars.slice(next).join("")));
      }

      divs[d].replaceChildren(...parts);
    }

    return ranges.length;
  }

  function rect(element) {
    if (!element) {
      return null;
    }

    const r = element.getBoundingClientRect();
    return { left: r.left, top: r.top, right: r.right, bottom: r.bottom };
  }

  function selectPageText() {
    const range = document.createRange();
    range.selectNodeContents(textBox());
    const selection = window.getSelection();
    selection.removeAllRanges();
    selection.addRange(range);
  }

  window.scrinium = {
    // pdf.js ships as ES modules, which Chromium won't load from file://, and a module worker can't
    // start from this page's (opaque) origin. So the app passes the source text in, the modules are
    // imported from blob: URLs, and pdf.js runs its worker code on this thread (globalThis.pdfjsWorker).
    async loadPdfJs(librarySource, workerSource) {
      try {
        const libraryUrl = URL.createObjectURL(new Blob([librarySource], { type: "text/javascript" }));
        const workerUrl = URL.createObjectURL(new Blob([workerSource], { type: "text/javascript" }));
        pdfjs = await import(libraryUrl);
        globalThis.pdfjsWorker = await import(workerUrl);
        post("ready");
      } catch (e) {
        setMessage("The page viewer could not start.");
        post("error:load " + e);
      }
    },

    async showPage(base64, newView) {
      const myGeneration = ++generation;
      view = readView(newView);
      try {
        await forget();
        const bytes = toBytes(base64);
        const hasOcrFontName = contains(bytes, ocrFontBytes);
        const task = pdfjs.getDocument({ data: bytes, isEvalSupported: false, BinaryDataFactory: AppBinaryDataFactory });
        currentTask = task;
        const pdf = await task.promise;
        if (myGeneration !== generation) {
          return;
        }

        const page = await pdf.getPage(1);
        if (myGeneration !== generation) {
          return;
        }

        currentPage = page;
        setMessage("");
        currentText = await page.getTextContent();
        if (myGeneration !== generation) {
          return;
        }

        currentIsOcr = hasOcrFontName;
        await draw(myGeneration, true);
        if (myGeneration === generation && !currentIsOcr && usesOcrFont(page, currentText)) {
          currentIsOcr = true;
          applyTint();
          report();
        }
      } catch (e) {
        if (myGeneration === generation) {
          setMessage("This page could not be drawn.");
          post("error:render " + e);
        }
      }
    },

    // Changes how the shown page is drawn without loading it again.
    async setView(newView) {
      const old = view;
      view = readView(newView);
      if (!currentPage) {
        return;
      }

      busy++;
      try {
        if (old.fit !== view.fit || old.percent !== view.percent || old.rotation !== view.rotation) {
          await draw(generation, view.marks.join("\n") !== old.marks.join("\n"));
        } else if (view.marks.join("\n") !== old.marks.join("\n")) {
          await drawText(generation, currentPage.getViewport({ scale: scaleFor(currentPage), rotation: rotation() }), scaleFor(currentPage), true);
        } else {
          applyTint();
          report();
        }
      } catch (e) {
        post("error:render " + e);
      } finally {
        busy--;
      }
    },

    // For checks: what the page shows now. "rotation" is the rotation as last drawn (null before the
    // first draw) and "busy" says a draw is still running, so a check can wait for the screen.
    // "overflowsWidth" says the page is wider than the pane, so it scrolls sideways (UI-18a).
    diagnostics() {
      const scroller = document.scrollingElement || document.documentElement;
      const spans = Array.from(textBox().querySelectorAll(":scope > span:not(.markedContent)"));
      const page = rect(canvas());
      const inside = page ? spans.filter((span) => {
        const r = span.getBoundingClientRect();
        const x = (r.left + r.right) / 2;
        const y = (r.top + r.bottom) / 2;
        return x >= page.left && x <= page.right && y >= page.top && y <= page.bottom;
      }).length : 0;
      return {
        loadId: window.scriniumLoadId,
        text: currentText ? currentText.items.map((item) => (item.str || "") + (item.hasEOL ? "\n" : "")).join("") : null,
        marks: textBox().querySelectorAll(".mark").length,
        isOcr: currentIsOcr,
        tinted: document.body.classList.contains("ocrTint"),
        rotation: drawnRotation,
        busy: busy > 0,
        percent: shownPercent,
        spans: spans.length,
        spansOnPage: inside,
        canvas: page,
        layer: rect(textBox()),
        fit: view.fit,
        overflowsWidth: scroller.scrollWidth > scroller.clientWidth,
      };
    },

    assetLoaded(id, base64) {
      const pending = pendingAssets.get(id);
      if (pending) {
        pendingAssets.delete(id);
        pending.resolve(toBytes(base64));
      }
    },

    assetFailed(id) {
      const pending = pendingAssets.get(id);
      if (pending) {
        pendingAssets.delete(id);
        assets.delete(pending.key);
        pending.reject(new Error("The app could not provide " + pending.key + "."));
      }
    },

    async clear() {
      generation++;
      await forget();
      setMessage("");
      const target = canvas();
      target.width = 0;
      target.height = 0;
      pageBox().style.width = "0";
      pageBox().style.height = "0";
    },
  };

  // A fitted page is drawn again when the room for it changes: the pane resized, or a scrollbar came
  // or went (UI-18a), which a window resize event doesn't see, so the html box itself is watched. A
  // change that leaves the scale as drawn draws nothing.
  let fittedWidth = 0;
  let fittedHeight = 0;
  new ResizeObserver(() => {
    const root = document.documentElement;
    if (root.clientWidth === fittedWidth && root.clientHeight === fittedHeight) {
      return;
    }

    fittedWidth = root.clientWidth;
    fittedHeight = root.clientHeight;
    clearTimeout(resizeTimer);
    resizeTimer = setTimeout(() => {
      if (view.fit !== "none" && currentPage && scaleFor(currentPage) !== drawnScale) {
        draw(generation, false).catch((e) => post("error:render " + e));
      }
    }, resizeDelayMs);
  }).observe(document.documentElement);

  // While the page has the keyboard focus, the app's keys still work. Ctrl+A selects the page's
  // text; Ctrl+C copies the selection (the browser's own).
  window.addEventListener("keydown", (e) => {
    let name = null;
    if (!e.ctrlKey && !e.altKey && !e.metaKey) {
      if (e.key === "F3") {
        name = e.shiftKey ? "Shift+F3" : "F3";
      } else if (!e.shiftKey && (e.key === "F6" || e.key === "F7")) {
        name = e.key;
      } else if (!e.shiftKey && /^[rsty]$/i.test(e.key)) {
        name = e.key.toUpperCase();
      } else if (!e.shiftKey && navigationKeys.has(e.key)) {
        name = e.key;
      }
    } else if (e.ctrlKey && !e.altKey && !e.metaKey) {
      const key = e.key.toLowerCase();
      if (e.key === "+" || e.key === "=") {
        name = "Control+Plus";
      } else if (e.key === "-") {
        name = "Control+Minus";
      } else if (e.key === "0") {
        name = "Control+0";
      } else if (e.key === "Tab") {
        name = e.shiftKey ? "Control+Shift+Tab" : "Control+Tab";
      } else if (e.shiftKey && key === "f") {
        name = "Control+Shift+F";
      } else if (!e.shiftKey && /^[fgkuw]$/.test(key)) {
        name = "Control+" + key.toUpperCase();
      } else if (!e.shiftKey && /^[1-5]$/.test(e.key)) {
        name = "Control+" + e.key;
      } else if (e.key === "F4") {
        name = "Control+F4";
      } else if (e.key === ",") {
        name = "Control+Comma";
      } else if (e.key === "/") {
        name = "Control+Slash";
      } else if (!e.shiftKey && key === "a") {
        e.preventDefault();
        selectPageText();
        return;
      }
    }

    if (name) {
      e.preventDefault();
      post("key:" + name);
    }
  });

  // The app closes its flyouts on a click in the page, which it can't see itself (UI-38). Nothing is
  // prevented, so selecting text works as before.
  window.addEventListener("pointerdown", () => post("pointer"), { capture: true, passive: true });

  // Ctrl+wheel zooms (one level per notch; a touchpad's stream of events is thinned out).
  window.addEventListener("wheel", (e) => {
    if (!e.ctrlKey) {
      return;
    }

    e.preventDefault();
    const now = Date.now();
    if (now - lastWheel < wheelDelayMs || e.deltaY === 0) {
      return;
    }

    lastWheel = now;
    post("key:" + (e.deltaY < 0 ? "Control+WheelUp" : "Control+WheelDown"));
  }, { passive: false });
})();
