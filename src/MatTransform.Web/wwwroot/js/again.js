/* A page on which something is still going on looks every two seconds how it stands: <script data-again="..." data-again-url="...">. The server writes a word for the state into it, and only when that is
   another one, or gone, the content is drawn anew. So nothing jumps or blinks, and nobody loses what they are doing. Without this script the browser loads the page again. */
(function () {
  'use strict';
  var PAUSE = 2000;
  var PARTS = ['main', '.mat-crumbs', '.mat-nav__list'];
  var here = document.currentScript.dataset.againUrl;
  var state = document.currentScript.dataset.again;

  // it stays while the content is exchanged, otherwise a screen reader would not read it out
  var news = document.createElement('div');
  news.className = 'mat-sr-only';
  news.setAttribute('role', 'status');
  document.body.append(news);

  /** Somebody answers a question, has a menu open, types or marks a text. */
  function inUse() {
    var typing = document.activeElement && document.activeElement.matches('input, textarea, select');
    return typing || !window.getSelection().isCollapsed || document.querySelector('dialog[open], .mat-menu:not([hidden])');
  }

  function draw(page) {
    var focus = document.activeElement;
    var held = focus.closest(PARTS.join()) ? focus.outerHTML : null;
    PARTS.forEach(function (part) {
      var there = document.querySelector(part);
      var next = page.querySelector(part);
      if (there && next) { there.replaceWith(next); }
    });
    document.title = page.title;
    var main = document.querySelector('main');
    window.MatUi.refresh(main);
    if (held) {
      var again = Array.from(document.querySelectorAll('a, button')).find(function (el) { return el.outerHTML === held; });
      (again || main).focus({ preventScroll: true });
    }
    news.textContent = Array.from(main.querySelectorAll('[data-news]'), function (el) { return el.textContent.trim(); }).join('. ');
  }

  /** The state after this look, or nothing when there is nothing more to wait for. */
  async function look() {
    if (inUse()) { return state; }
    var answer = await fetch(here);
    if (answer.redirected || answer.status === 404) { window.location.replace(here); return null; } // signed out, or somebody has deleted it
    if (!answer.ok) { return state; }
    var page = new DOMParser().parseFromString(await answer.text(), 'text/html');
    var script = page.querySelector('script[data-again]');
    var now = script ? script.dataset.again : null;
    if (now !== state) {
      if (inUse()) { return state; }
      draw(page);
    }
    return now;
  }

  async function wait() {
    while (state) {
      await new Promise(function (done) { setTimeout(done, PAUSE); });
      if (document.hidden) { await new Promise(function (seen) { document.addEventListener('visibilitychange', seen, { once: true }); }); }
      try { state = await look(); } catch { /* no network at the moment */ }
    }
  }

  wait();
})();
