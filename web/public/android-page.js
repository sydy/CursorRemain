(function () {
  function fmtSize(bytes) {
    if (!bytes) return "";
    return (bytes / 1048576).toFixed(2) + " MB";
  }
  fetch("/api/android/update", { cache: "no-store", credentials: "same-origin" })
    .then(function (r) { if (!r.ok) throw new Error("not-ready"); return r.json(); })
    .then(function (data) {
      var ver = document.getElementById("verLabel");
      if (ver) ver.textContent = "Android v" + data.versionName + " · 最新正式版";
      var notes = document.getElementById("releaseNotes");
      if (notes && data.notes) notes.textContent = data.notes;
      var btn = document.getElementById("downloadBtn");
      if (btn && data.apkUrl) btn.setAttribute("href", data.apkUrl);
      var meta = document.getElementById("metaInfo");
      if (meta) {
        var parts = [];
        if (data.size) parts.push("大小 " + fmtSize(data.size));
        if (data.sha256) parts.push("SHA-256: " + data.sha256);
        if (data.publishedAt) parts.push("发布于 " + data.publishedAt);
        meta.textContent = parts.join("\n") || "";
        meta.style.whiteSpace = "pre-line";
      }
    })
    .catch(function () {
      var ver = document.getElementById("verLabel");
      if (ver) ver.textContent = "Android 版 · 可直接下载最新包";
    });
})();
