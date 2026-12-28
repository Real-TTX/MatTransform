/* What the workbench does beside js/parts.js: the address follows the place somebody looks at, and as long as the server still counts the page asks for its numbers. The element with
   data-bench says where the page is: its address, data-title, data-field, data-counting (the name of what is being counted) and data-news for a screen reader. What is said about a lost
   connection stands in templates of the page: "bench-signed-out" and "bench-no-network", each with "-unsaved" for a change that has not arrived. */
(function () {
  'use strict';
  var PAUSE = 2000;
  var UNDO = 12000;
  var STACKED = window.matchMedia('(max-width: 1199px)');
  var field = place().dataset.field;
  var station = stationOf(place());
  var counting = false;

  // it stays while the parts are exchanged, otherwise a screen reader would not read it out
  var news = document.createElement('div');
  news.className = 'mat-sr-only';
  news.setAttribute('role', 'status');
  document.body.append(news);
  var note = document.createElement('div');
  note.setAttribute('role', 'alert');

  function place() { return document.querySelector('[data-bench]'); }

  function stationOf(there) { return there.dataset.bench.split(/[/?]/)[3]; }

  function follow(went) {
    var now = place().dataset;
    if (went === 'on') { window.history.pushState(null, '', now.bench); } else { window.history.replaceState(null, '', now.bench); }
    document.title = document.title.replace(/^.* · /, function () { return now.title + ' · '; });
    document.querySelector('.mat-crumbs [aria-current]').textContent = now.title;
    if (now.news && news.textContent !== now.news) { news.textContent = now.news; }
    if (went && now.field !== field) {
      if (STACKED.matches) { window.scrollTo(0, 0); }
      var line = document.querySelector('.tf-fieldline.is-here');
      if (line) { line.scrollIntoView({ block: 'nearest' }); }
    }
    field = now.field;
    if (stationOf(place()) !== station) { dismiss(); } // it speaks of what somebody has left behind, and would stand in front of something new
    station = stationOf(place());
    count();
  }

  function rest(time) { return new Promise(function (done) { setTimeout(done, time); }); }

  async function count() {
    if (counting) { return; }
    counting = true;
    while (place().dataset.counting) {
      if (document.hidden) { await new Promise(function (seen) { document.addEventListener('visibilitychange', seen, { once: true }); }); }
      var now = place().dataset;
      try {
        var seen = await window.TfParts.look(now.bench + (now.bench.includes('?') ? '&' : '?') + 'handler=Numbers&open=' + now.open);
        await rest(seen ? 100 : PAUSE); // the server holds the question until there is something new
      } catch { await rest(PAUSE); }
    }
    counting = false;
  }

  /** Above the page, or in the dialog that covers it. */
  function say(id, unsaved) {
    var name = unsaved ? id + '-unsaved' : id;
    var over = document.querySelector('dialog[open] .mat-dialog__body');
    if (note.dataset.says === name && note.isConnected) { return; } // it has been read out already
    note.dataset.says = name;
    note.replaceChildren(document.getElementById(name).content.cloneNode(true));
    if (over) { over.prepend(note); } else { document.querySelector('[data-part="message"]').before(note); }
  }

  /** Takes the notes with a button away. */
  function dismiss() { document.querySelectorAll('.tf-undo').forEach(function (undo) { undo.closest('.mat-toast').querySelector('.mat-alert__close').click(); }); }

  /** What was just done, once. Its button takes it back, so it stays longer than others. */
  function announce() {
    var said = document.querySelector('[data-said]');
    if (!said) { return; }
    said.remove();
    var words = said.dataset;
    dismiss(); // it can only take back the last change
    window.MatUi.toast(words.said, { tone: words.tone, timeout: words.undo ? UNDO : undefined });
    if (!words.undo) { return; }
    var toast = document.querySelector('.mat-toasts').lastElementChild;
    var undo = document.createElement('button');
    undo.className = 'mat-btn mat-btn--ghost mat-btn--sm tf-undo';
    undo.textContent = words.undoText;
    undo.name = 'undo';
    undo.value = words.undo;
    undo.setAttribute('form', 'undo');
    undo.dataset.fetch = '';
    toast.querySelector('.mat-alert__body').append(undo);
  }

  document.addEventListener('tf:drawn', function (e) {
    note.remove();
    follow(e.detail.went);
    announce();
  });

  document.addEventListener('tf:lost', function (e) {
    var now = place().dataset;
    if (e.detail.url && new URL(e.detail.url).pathname === '/login') {
      e.preventDefault();
      say('bench-signed-out', e.detail.unsaved);
      note.querySelector('a').href = '/login?returnUrl=' + encodeURIComponent(now.bench);
    } else if (e.detail.status === 0) {
      e.preventDefault();
      say('bench-no-network', e.detail.unsaved);
    } else {
      e.detail.home = now.bench;
      e.detail.text = now.failed;
    }
  });

  window.addEventListener('popstate', function () { window.TfParts.go(window.location.href, true); });

  document.body.addEventListener('click', function (e) { if (e.target.closest('[data-again-now]') && !window.TfParts.hurry()) { window.TfParts.go(place().dataset.bench, true); } });
  document.body.addEventListener('change', function (e) { if (e.target.matches('[data-go]')) { window.TfParts.go(e.target.value); } });

  // up and down through the fields and the rows: the tab key stops only once in each list
  document.body.addEventListener('keydown', function (e) {
    var list = (e.key === 'ArrowDown' || e.key === 'ArrowUp') && e.target.matches('a') && e.target.closest('.tf-fields, .tf-rows');
    if (!list) { return; }
    var links = Array.from(list.querySelectorAll('a'));
    var next = links[links.indexOf(e.target) + (e.key === 'ArrowDown' ? 1 : -1)];
    e.preventDefault();
    if (next) { next.focus(); }
  });

  follow('');
  announce();
})();
