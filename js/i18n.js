(function () {
  "use strict";

  var DEFAULT_LANG = "en";
  var STORAGE_KEY = "modular-render.lang";
  var QUERY_PARAM = "lang";

  var SUPPORTED_LOCALES = {
    en: { code: "en", query: "en", file: null },
    "pt-BR": { code: "pt-BR", query: "pt-br", file: "locales/pt-br.json" }
  };

  var localeCache = new Map();
  var defaultSnapshots = null;
  var currentLang = DEFAULT_LANG;
  var currentDict = null;
  var activeRequestId = 0;

  function normalizeLang(value) {
    if (!value || typeof value !== "string") {
      return null;
    }
    var trimmed = value.trim().toLowerCase().replace("_", "-");
    if (trimmed === "en" || trimmed.indexOf("en-") === 0) {
      return "en";
    }
    if (trimmed === "pt" || trimmed === "pt-br" || trimmed.indexOf("pt-") === 0) {
      return "pt-BR";
    }
    return null;
  }

  function readQueryLang() {
    try {
      var params = new URLSearchParams(window.location.search);
      return normalizeLang(params.get(QUERY_PARAM));
    } catch (_err) {
      return null;
    }
  }

  function writeQueryLang(code) {
    var locale = SUPPORTED_LOCALES[code];
    if (!locale || !window.history || typeof window.history.replaceState !== "function") {
      return;
    }
    try {
      var url = new URL(window.location.href);
      url.searchParams.set(QUERY_PARAM, locale.query);
      window.history.replaceState(null, "", url.pathname + url.search + url.hash);
    } catch (_err) {
      // Ignore history API restrictions in opaque origins.
    }
  }

  function readStoredLang() {
    try {
      return normalizeLang(window.localStorage.getItem(STORAGE_KEY));
    } catch (_err) {
      return null;
    }
  }

  function writeStoredLang(code) {
    try {
      window.localStorage.setItem(STORAGE_KEY, code);
    } catch (_err) {
      // Ignore storage quota or private-mode restrictions.
    }
  }

  function captureDefaultSnapshots() {
    if (defaultSnapshots !== null) {
      return defaultSnapshots;
    }

    var textEntries = [];
    document.querySelectorAll("[data-i18n]").forEach(function (el) {
      textEntries.push({
        el: el,
        key: el.getAttribute("data-i18n"),
        original: el.textContent
      });
    });

    var htmlEntries = [];
    document.querySelectorAll("[data-i18n-html]").forEach(function (el) {
      htmlEntries.push({
        el: el,
        key: el.getAttribute("data-i18n-html"),
        original: el.innerHTML
      });
    });

    var attrEntries = [];
    document.querySelectorAll("[data-i18n-attr]").forEach(function (el) {
      var spec = el.getAttribute("data-i18n-attr") || "";
      spec.split(",").forEach(function (pair) {
        var idx = pair.indexOf(":");
        if (idx <= 0) {
          return;
        }
        var attr = pair.slice(0, idx).trim();
        var key = pair.slice(idx + 1).trim();
        if (!attr || !key) {
          return;
        }
        attrEntries.push({
          el: el,
          attr: attr,
          key: key,
          original: el.getAttribute(attr) || ""
        });
      });
    });

    defaultSnapshots = {
      text: textEntries,
      html: htmlEntries,
      attrs: attrEntries
    };
    return defaultSnapshots;
  }

  function updateLanguageStatus(message) {
    document.querySelectorAll("[data-lang-status]").forEach(function (el) {
      if (message) {
        el.textContent = message;
        el.hidden = false;
      } else {
        el.textContent = "";
        el.hidden = true;
      }
    });
  }

  function updateLanguageControls(code) {
    document.querySelectorAll("[data-lang-select]").forEach(function (selectEl) {
      if (selectEl.value !== code) {
        selectEl.value = code;
      }
    });
  }

  function notifyLanguageChange(code) {
    if (typeof document.dispatchEvent === "function" && typeof window.CustomEvent === "function") {
      document.dispatchEvent(new window.CustomEvent("modular-render:langchange", {
        detail: { lang: code }
      }));
    }
  }

  function applyDictionary(code, dict) {
    var snapshots = captureDefaultSnapshots();

    snapshots.text.forEach(function (entry) {
      var value = dict && Object.prototype.hasOwnProperty.call(dict, entry.key)
        ? dict[entry.key]
        : entry.original;
      entry.el.textContent = value;
    });

    snapshots.html.forEach(function (entry) {
      var value = dict && Object.prototype.hasOwnProperty.call(dict, entry.key)
        ? dict[entry.key]
        : entry.original;
      entry.el.innerHTML = value;
    });

    snapshots.attrs.forEach(function (entry) {
      var value = dict && Object.prototype.hasOwnProperty.call(dict, entry.key)
        ? dict[entry.key]
        : entry.original;
      entry.el.setAttribute(entry.attr, value);
    });

    document.documentElement.lang = code;
    currentLang = code;
    currentDict = dict || null;
    updateLanguageStatus("");
    updateLanguageControls(code);
    notifyLanguageChange(code);
  }

  function loadLocale(code) {
    var locale = SUPPORTED_LOCALES[code];
    if (!locale || !locale.file) {
      return Promise.resolve(null);
    }
    if (localeCache.has(code)) {
      return Promise.resolve(localeCache.get(code));
    }

    return fetch(locale.file, { credentials: "same-origin" })
      .then(function (response) {
        if (!response.ok) {
          throw new Error("Failed to load locale '" + code + "' (HTTP " + response.status + ")");
        }
        return response.json();
      })
      .then(function (data) {
        localeCache.set(code, data);
        return data;
      });
  }

  function setLanguage(targetCode, options) {
    var normalized = normalizeLang(targetCode) || DEFAULT_LANG;
    var persist = !options || options.persist !== false;
    var requestId = ++activeRequestId;

    if (normalized === DEFAULT_LANG) {
      if (defaultSnapshots !== null || currentLang !== DEFAULT_LANG) {
        applyDictionary(DEFAULT_LANG, null);
      } else {
        document.documentElement.lang = DEFAULT_LANG;
        currentDict = null;
        updateLanguageStatus("");
        updateLanguageControls(DEFAULT_LANG);
        notifyLanguageChange(DEFAULT_LANG);
      }
      if (persist) {
        writeStoredLang(DEFAULT_LANG);
        writeQueryLang(DEFAULT_LANG);
      }
      return Promise.resolve();
    }

    return loadLocale(normalized)
      .then(function (dict) {
        if (requestId !== activeRequestId) {
          return;
        }
        applyDictionary(normalized, dict);
        if (persist) {
          writeStoredLang(normalized);
          writeQueryLang(normalized);
        }
      })
      .catch(function (err) {
        if (requestId !== activeRequestId) {
          return;
        }
        updateLanguageControls(currentLang);
        var hint = window.location && window.location.protocol === "file:"
          ? "Serve over HTTP (e.g. python -m http.server 8000) to load translations."
          : "Could not load translation file.";
        updateLanguageStatus(hint);
        if (window.console && typeof window.console.warn === "function") {
          window.console.warn("[i18n]", err);
        }
      });
  }

  function bindLanguageControls() {
    document.querySelectorAll("[data-lang-select]").forEach(function (selectEl) {
      selectEl.addEventListener("change", function () {
        setLanguage(selectEl.value, { persist: true });
      });
    });
  }

  window.ModularRenderI18n = {
    t: function (key, fallback) {
      if (currentDict && Object.prototype.hasOwnProperty.call(currentDict, key)) {
        return currentDict[key];
      }
      return fallback;
    },
    getLanguage: function () {
      return currentLang;
    },
    setLanguage: setLanguage
  };

  function init() {
    bindLanguageControls();

    var queryLang = readQueryLang();
    var storedLang = readStoredLang();

    if (queryLang) {
      setLanguage(queryLang, { persist: true });
      return;
    }

    if (storedLang) {
      setLanguage(storedLang, { persist: true });
      return;
    }

    updateLanguageControls(DEFAULT_LANG);
    notifyLanguageChange(DEFAULT_LANG);
  }

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", init);
  } else {
    init();
  }
})();
