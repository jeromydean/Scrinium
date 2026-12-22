// Scrinium page viewer (UI-3). Called from PdfPageView through InvokeScript (see PdfPageScript.cs);
// answers through invokeCSharpAction, which Avalonia.Controls.WebView provides.
//
// Messages to the app: "ready" (pdf.js loaded), "rendered", "error:<text>", "key:<KeyboardEvent.key>",
// "asset:<id>:<kind>:<filename>" (VIEW-1: pdf.js wants an optional file; answered by assetLoaded or
// assetFailed).
"use strict";

(() => {
  // Chosen once per page load (DOCK-1): the docking check reads it to tell whether moving a tab
  // loaded the page again.
  window.scriniumLoadId = Date.now().toString(36) + "-" + Math.random().toString(36).slice(2, 10);

  const navigationKeys = new Set(["ArrowLeft", "ArrowRight", "PageUp", "PageDown", "Home", "End", "Escape"]);
  const resizeDelayMs = 100;

  let pdfjs = null;
  let currentPage = null;

  // The loading task of the shown (or loading) PDF; destroying it frees the document (pdf.js 6 has
  // no destroy() on the document itself).
  let currentTask = null;
  let renderTask = null;
  let generation = 0;
  let resizeTimer = 0;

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

  function canvas() { return document.getElementById("page"); }

  function messageBox() { return document.getElementById("message"); }

  function setMessage(text) {
    messageBox().textContent = text;
    messageBox().style.display = text ? "block" : "none";
    canvas().style.display = text ? "none" : "block";
  }

  async function forget() {
    if (renderTask) {
      renderTask.cancel();
      renderTask = null;
    }

    currentPage = null;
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

  // Draws the current page to fit the window's width, sharp on high-DPI screens.
  async function draw(myGeneration) {
    if (!currentPage) {
      return;
    }

    if (renderTask) {
      renderTask.cancel();
    }

    const target = canvas();
    const ratio = window.devicePixelRatio || 1;
    const width = Math.max(document.documentElement.clientWidth, 1);
    const scale = width / currentPage.getViewport({ scale: 1 }).width;
    const viewport = currentPage.getViewport({ scale: scale * ratio });
    target.width = Math.floor(viewport.width);
    target.height = Math.floor(viewport.height);
    target.style.width = Math.floor(viewport.width / ratio) + "px";
    target.style.height = Math.floor(viewport.height / ratio) + "px";

    const task = currentPage.render({ canvas: target, viewport });
    renderTask = task;
    try {
      await task.promise;
      if (myGeneration === generation) {
        post("rendered");
      }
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

    async showPage(base64) {
      const myGeneration = ++generation;
      try {
        await forget();
        const task = pdfjs.getDocument({ data: toBytes(base64), isEvalSupported: false, BinaryDataFactory: AppBinaryDataFactory });
        currentTask = task;
        const pdf = await task.promise;
        if (myGeneration !== generation) {
          return;
        }

        currentPage = await pdf.getPage(1);
        if (myGeneration !== generation) {
          return;
        }

        setMessage("");
        await draw(myGeneration);
      } catch (e) {
        if (myGeneration === generation) {
          setMessage("This page could not be drawn.");
          post("error:render " + e);
        }
      }
    },

    async showMessage(text) {
      generation++;
      await forget();
      setMessage(text);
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
    },
  };

  window.addEventListener("resize", () => {
    clearTimeout(resizeTimer);
    resizeTimer = setTimeout(() => {
      draw(generation).catch((e) => post("error:render " + e));
    }, resizeDelayMs);
  });

  // While the page has the keyboard focus, the app's keys still flip pages.
  window.addEventListener("keydown", (e) => {
    if (navigationKeys.has(e.key)) {
      e.preventDefault();
      post("key:" + e.key);
    }
  });
})();
