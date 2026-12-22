(function () {
  "use strict";

  var STORAGE_KEY = "modular-render.theme";
  var LIGHT = "light";
  var DARK = "dark";

  function readStoredTheme() {
    try {
      var value = window.localStorage.getItem(STORAGE_KEY);
      return value === DARK || value === LIGHT ? value : null;
    } catch (_err) {
      return null;
    }
  }

  function writeStoredTheme(theme) {
    try {
      window.localStorage.setItem(STORAGE_KEY, theme);
    } catch (_err) {
      // Ignore storage quota or private-mode restrictions.
    }
  }

  function getPreferredTheme() {
    var stored = readStoredTheme();
    if (stored) {
      return stored;
    }
    if (window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches) {
      return DARK;
    }
    return LIGHT;
  }

  function getCurrentTheme() {
    var attr = document.documentElement.getAttribute("data-bs-theme");
    return attr === DARK ? DARK : LIGHT;
  }

  function translate(key, fallback) {
    if (window.ModularRenderI18n && typeof window.ModularRenderI18n.t === "function") {
      return window.ModularRenderI18n.t(key, fallback);
    }
    return fallback;
  }

  function syncToggleUI(theme) {
    var nextIsDark = theme !== DARK;
    var labelKey = nextIsDark ? "theme.dark" : "theme.light";
    var labelFallback = nextIsDark ? "Dark" : "Light";
    var ariaKey = nextIsDark ? "theme.switchToDark" : "theme.switchToLight";
    var ariaFallback = nextIsDark ? "Switch to dark theme" : "Switch to light theme";

    var labelText = translate(labelKey, labelFallback);
    var ariaText = translate(ariaKey, ariaFallback);

    document.querySelectorAll("[data-theme-toggle]").forEach(function (btn) {
      btn.setAttribute("aria-pressed", theme === DARK ? "true" : "false");
      btn.setAttribute("aria-label", ariaText);
      btn.setAttribute("title", ariaText);
      var label = btn.querySelector("[data-theme-label]");
      if (label) {
        label.textContent = labelText;
      }
    });
  }

  function applyTheme(theme, options) {
    var resolved = theme === DARK ? DARK : LIGHT;
    var persist = !options || options.persist !== false;

    document.documentElement.setAttribute("data-bs-theme", resolved);
    if (persist) {
      writeStoredTheme(resolved);
    }
    syncToggleUI(resolved);
  }

  function bindControls() {
    document.querySelectorAll("[data-theme-toggle]").forEach(function (btn) {
      btn.addEventListener("click", function () {
        var next = getCurrentTheme() === DARK ? LIGHT : DARK;
        applyTheme(next, { persist: true });
      });
    });

    if (window.matchMedia) {
      var media = window.matchMedia("(prefers-color-scheme: dark)");
      var onChange = function (event) {
        if (readStoredTheme() === null) {
          applyTheme(event.matches ? DARK : LIGHT, { persist: false });
        }
      };
      if (typeof media.addEventListener === "function") {
        media.addEventListener("change", onChange);
      }
    }

    document.addEventListener("modular-render:langchange", function () {
      syncToggleUI(getCurrentTheme());
    });
  }

  function init() {
    bindControls();
    applyTheme(getPreferredTheme(), { persist: false });
  }

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", init);
  } else {
    init();
  }
})();
