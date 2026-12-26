/* MatTransform as an app: the service worker (sw.js) and the button "App installieren" (data-install), which shows only where the browser offers it. */
(function () {
  'use strict';
  if ('serviceWorker' in navigator && window.isSecureContext) {
    window.addEventListener('load', function () { navigator.serviceWorker.register('/sw.js').catch(function () { /* the app works without it */ }); });
  }

  var offer = null;
  var buttons = document.querySelectorAll('[data-install]');
  function show(on) { buttons.forEach(function (button) { button.hidden = !on; }); }
  window.addEventListener('beforeinstallprompt', function (e) { e.preventDefault(); offer = e; show(true); });
  window.addEventListener('appinstalled', function () { offer = null; show(false); });
  buttons.forEach(function (button) {
    button.addEventListener('click', function () { if (offer) { offer.prompt(); offer = null; show(false); } });
  });
})();
