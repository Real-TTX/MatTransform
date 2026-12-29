/* Asks before what was typed gets lost: a form with data-leave. data-changed on it says that it has come back from the server with what was typed, data-free on a
   field that it does not count. */
(function () {
  'use strict';
  var form = document.querySelector('form[data-leave]');
  if (!form) { return; }
  var words = document.documentElement.dataset;
  var before = null;
  var leaving = false;

  function now() {
    var free = Array.from(form.querySelectorAll('[data-free]'), function (field) { return field.name; });
    return JSON.stringify(Array.from(new FormData(form)).filter(function (pair) { return free.indexOf(pair[0]) < 0; }));
  }

  function changed() { return !leaving && before !== null && (form.dataset.changed === 'True' || now() !== before); }

  window.addEventListener('load', function () { before = now(); }); // the toolkit has set up its fields by then
  window.addEventListener('pageshow', function () { leaving = false; });
  window.addEventListener('beforeunload', function (e) { if (changed()) { e.preventDefault(); } });
  window.addEventListener('submit', function (e) { if (!e.defaultPrevented) { leaving = true; } });

  document.addEventListener('click', function (e) {
    var link = e.target.closest('a[href]');
    if (!link || e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey || link.target || link.hasAttribute('download')) { return; }
    if (link.getAttribute('href').charAt(0) === '#' || !changed()) { return; }
    e.preventDefault();
    window.MatUi.confirm(words.leaveText, { title: words.leaveTitle, ok: words.leaveOk, danger: true }).then(function (yes) {
      if (yes) { leaving = true; window.location.assign(link.href); }
    });
  });
})();
