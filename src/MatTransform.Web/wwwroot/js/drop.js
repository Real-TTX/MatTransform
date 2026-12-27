/* Files that are chosen or dropped go off at once: <form data-drop> around a zone of the toolkit. A file may be dropped anywhere on the page, and a veil over all of it says so. What is
   too much altogether is said before it travels, because the server would have to break off. data-files and data-size (MB) say how much is allowed, data-too-many and data-too-large what
   to say, with {0} for how much it is, data-over and data-busy what stands on the veil. */
(function () {
  'use strict';
  var MEGABYTE = 1024 * 1024;
  var form = document.querySelector('form[data-drop]');
  if (!form) { return; }
  var field = form.querySelector('input[type=file]');
  var zone = field.closest('.mat-dropzone');
  var problem = form.querySelector('[data-drop-problem]');

  /** The veil: 'over' while files hang above the page, 'busy' while they travel, else nothing. */
  function veil(state) {
    if (form.dataset.veil === state) { return; }
    form.dataset.veil = state;
    form.querySelector('[data-drop-news]').textContent = form.dataset[state] || '';
  }

  /** What is too much, or nothing. */
  function check(files) {
    var size = Math.ceil(files.reduce(function (sum, file) { return sum + file.size; }, 0) / MEGABYTE);
    if (files.length > Number(form.dataset.files)) { return form.dataset.tooMany.replace('{0}', files.length); }
    return size > Number(form.dataset.size) ? form.dataset.tooLarge.replace('{0}', size.toLocaleString(document.documentElement.lang)) : '';
  }

  function send() {
    var files = Array.from(field.files);
    if (files.length === 0) { return; }
    var wrong = check(files);
    problem.hidden = !wrong;
    problem.querySelector('.mat-alert__body').textContent = wrong;
    if (wrong) {
      field.value = '';
      problem.scrollIntoView({ block: 'center' });
      return;
    }
    form.requestSubmit();
    veil('busy');
  }

  field.addEventListener('change', send);

  function hasFiles(e) { return e.dataTransfer && Array.from(e.dataTransfer.types).includes('Files'); }
  function isBusy() { return form.dataset.veil === 'busy'; }

  // beside the zone the browser would open the file in place of the page
  document.addEventListener('dragover', function (e) {
    if (!hasFiles(e)) { return; }
    e.preventDefault();
    if (!isBusy()) { veil('over'); }
  });
  document.addEventListener('dragleave', function (e) {
    if (!e.relatedTarget && !isBusy()) { veil(''); }
  });
  document.addEventListener('drop', function (e) {
    if (!hasFiles(e)) { return; }
    e.preventDefault();
    if (isBusy()) { return; }
    veil('');
    if (zone.contains(e.target)) { return; } // the toolkit takes these
    field.files = e.dataTransfer.files;
    send();
  });

  // back from the page behind it
  window.addEventListener('pageshow', function (e) {
    if (e.persisted) { veil(''); field.value = ''; }
  });
})();
