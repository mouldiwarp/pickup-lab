// Pickup Lab Help: search over window.HELP_INDEX (search-index.js). Shared by the Mac and Windows apps.
// The apps can open "page.html?q=words" to start a search.
(function () {
  "use strict";
  var input = document.getElementById("help-search");
  var results = document.getElementById("results");
  var content = document.getElementById("content");
  if (!input || !results || !content) return;
  var index = window.HELP_INDEX || [];

  function esc(s) {
    return s.replace(/[&<>"]/g, function (c) { return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" }[c]; });
  }
  function highlight(text, words) {
    var out = esc(text);
    words.forEach(function (w) {
      var re = new RegExp("(" + esc(w).replace(/[.*+?^${}()|[\]\\]/g, "\\$&") + ")", "gi");
      out = out.replace(re, "<mark>$1</mark>");
    });
    return out;
  }
  function snippet(text, words) {
    var lower = text.toLowerCase(), at = -1;
    for (var i = 0; i < words.length && at < 0; i++) at = lower.indexOf(words[i]);
    if (at < 0) return text.slice(0, 160) + (text.length > 160 ? "…" : "");
    var start = Math.max(0, at - 60), end = Math.min(text.length, at + 120);
    return (start > 0 ? "…" : "") + text.slice(start, end) + (end < text.length ? "…" : "");
  }
  function search(q) {
    var words = q.toLowerCase().split(/\s+/).filter(function (w) { return w.length > 0; });
    if (words.length === 0) { results.hidden = true; content.hidden = false; return; }
    var hits = [];
    index.forEach(function (e) {
      var h = e.heading.toLowerCase(), t = e.text.toLowerCase(), score = 0;
      for (var i = 0; i < words.length; i++) {
        var w = words[i], inH = h.indexOf(w) >= 0, inT = t.indexOf(w) >= 0;
        if (!inH && !inT) return;
        score += (inH ? 10 : 0) + (inT ? 1 : 0);
      }
      if (h === q.toLowerCase().trim()) score += 50;
      hits.push({ e: e, score: score });
    });
    hits.sort(function (a, b) { return b.score - a.score; });
    var html = "<h1>Search: " + esc(q) + "</h1>";
    if (hits.length === 0) {
      html += '<p class="none">No help topics match. Try fewer or shorter words.</p>';
    } else {
      hits.slice(0, 40).forEach(function (hit) {
        var e = hit.e;
        html += '<a class="result" href="' + esc(e.url) + '">' +
          '<div class="where">' + esc(e.page) + "</div>" +
          '<div class="title">' + highlight(e.heading, words) + "</div>" +
          '<div class="snippet">' + highlight(snippet(e.text, words), words) + "</div></a>";
      });
    }
    results.innerHTML = html;
    results.hidden = false;
    content.hidden = true;
  }

  var timer = null;
  input.addEventListener("input", function () {
    clearTimeout(timer);
    timer = setTimeout(function () { search(input.value); }, 120);
  });
  input.addEventListener("keydown", function (ev) {
    if (ev.key === "Escape") { input.value = ""; search(""); }
    if (ev.key === "Enter") {
      var first = results.querySelector(".result");
      if (first && !results.hidden) first.click();
    }
  });
  document.addEventListener("keydown", function (ev) {
    var mod = ev.metaKey || ev.ctrlKey;
    if ((mod && ev.key === "f") || (ev.key === "/" && document.activeElement !== input)) {
      ev.preventDefault();
      input.focus();
      input.select();
    }
  });

  var q = new URLSearchParams(location.search).get("q");
  if (q) { input.value = q; search(q); }
})();
