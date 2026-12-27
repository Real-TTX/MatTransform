/* What the workbench does beside js/parts.js: the address follows the place somebody looks at, and as long as the server still counts the page asks for its numbers. The element with
   data-bench says where the page is: its address, data-title, data-field, data-counting (the name of what is being counted) and data-news for a screen reader. */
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
        await window.TfParts.look(now.bench + (now.bench.includes('?') ? '&' : '?') + 'handler=Numbers&open=' + now.open);
        await rest(100); // the server holds the question until there is something new
      } catch { await rest(PAUSE); }
    }
    counting = false;
  }

  function note(id) { document.querySelector('[data-part="notes"]').replaceChildren(document.getElementById(id).content.cloneNode(true)); }

  document.addEventListener('tf:drawn', function (e) { follow(e.detail.went); });

  document.addEventListener('tf:lost', function (e) {
    if (e.detail.url && new URL(e.detail.url).pathname === '/login') {
      e.preventDefault();
      note('bench-signed-out');
      document.querySelector('[data-part="notes"] a').href = '/login?returnUrl=' + encodeURIComponent(place().dataset.bench);
    } else if (e.detail.status === 0) {
      e.preventDefault();
      note('bench-no-network');
    }
  });

  window.addEventListener('popstate', function () { window.TfParts.go(window.location.href, true); });

  document.body.addEventListener('click', function (e) { if (e.target.closest('[data-again-now]')) { window.TfParts.go(place().dataset.bench, true); } });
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
