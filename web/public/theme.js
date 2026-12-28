/* 余量计 Remain · 用量明细主题初始化
 * 在样式加载前确定 data-theme，避免首屏闪烁；默认亮色，可切换暗色或跟随系统。
 */
(function () {
  "use strict";

  var STORAGE_KEY = "cursorremain.theme.v1";
  var VALID = { light: true, dark: true, auto: true };
  var root = document.documentElement;
  var media = typeof window.matchMedia === "function"
    ? window.matchMedia("(prefers-color-scheme: dark)")
    : null;

  function normalize(value) {
    return VALID[value] ? value : "light";
  }

  function readPreference() {
    try {
      return normalize(window.localStorage.getItem(STORAGE_KEY));
    } catch (_) {
      return "light";
    }
  }

  var preference = readPreference();

  function resolvedTheme() {
    if (preference === "auto") return media && media.matches ? "dark" : "light";
    return preference;
  }

  function paint() {
    var theme = resolvedTheme();
    root.setAttribute("data-theme", theme);
    root.setAttribute("data-theme-pref", preference);
    root.style.colorScheme = theme;

    var colorScheme = document.querySelector('meta[name="color-scheme"]');
    if (colorScheme) colorScheme.setAttribute("content", theme);

    var themeColor = document.querySelector('meta[name="theme-color"]');
    if (themeColor) themeColor.setAttribute("content", theme === "dark" ? "#0b0e14" : "#f2f4f8");
  }

  function notify() {
    try {
      window.dispatchEvent(new CustomEvent("cr:themechange", {
        detail: { preference: preference, theme: resolvedTheme() },
      }));
    } catch (_) { /* 旧内核不支持 CustomEvent 构造时忽略 */ }
  }

  paint();

  window.CRTheme = {
    key: STORAGE_KEY,
    get: function () { return preference; },
    resolved: function () { return resolvedTheme(); },
    set: function (next) {
      var value = normalize(next);
      if (value !== preference) {
        preference = value;
        try { window.localStorage.setItem(STORAGE_KEY, value); } catch (_) { /* ignore */ }
      }
      paint();
      notify();
    },
  };

  if (media) {
    var onSystemChange = function () {
      if (preference !== "auto") return;
      paint();
      notify();
    };
    if (typeof media.addEventListener === "function") media.addEventListener("change", onSystemChange);
    else if (typeof media.addListener === "function") media.addListener(onSystemChange);
  }

  window.addEventListener("storage", function (ev) {
    if (ev.key !== STORAGE_KEY) return;
    preference = normalize(ev.newValue);
    paint();
    notify();
  });
})();