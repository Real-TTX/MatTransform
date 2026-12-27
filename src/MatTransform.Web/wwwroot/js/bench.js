/* What the workbench does beside js/parts.js: the address follows the place somebody looks at, and as long as the server still counts the page asks for its numbers. The element with
   data-bench says where the page is: its address, data-title, data-field, data-counting (the name of what is being counted) and data-news for a screen reader. What is said about a lost
   connection stands in templates of the page: "bench-signed-out" and "bench-no-network", each with "-unsaved" for a change that has not arrived. */
(function () {
  'use strict';
  var PAUSE = 2000;
  var STACKED = window.matchMedia('(max-width: 1199px)');
  var field = place().dataset.field;
  var counting = false;

  // it stays while the parts are exchanged, otherwise a screen reader would not read it out
  var news = document.createElement('div');
  news.className = 'mat-sr-only';
  news.setAttribute('role', 'status');
  document.body.append(news);
  var note = document.createElement('div');
  note.setAttribute('role', 'alert');

  function place() { return document.querySelector('[data-bench]'); }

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

  document.addEventListener('tf:drawn', function (e) {
    note.remove();
    follow(e.detail.went);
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
})();
