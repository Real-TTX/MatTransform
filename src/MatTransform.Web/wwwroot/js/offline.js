/* The offline page: shows the language of the browser, tries again by the button and as soon as the network is back. */
(function () {
  'use strict';
  var german = (navigator.language || 'en').slice(0, 2).toLowerCase() === 'de';
  document.documentElement.lang = german ? 'de' : 'en';
  document.querySelectorAll('[lang="de"], [lang="en"]').forEach(function (part) {
    if (part !== document.documentElement) { part.hidden = part.lang !== document.documentElement.lang; }
  });
  function again() { if (location.pathname === '/offline.html') { location.replace('/'); } else { location.reload(); } }
  document.getElementById('again').addEventListener('click', again);
  window.addEventListener('online', again);
})();
