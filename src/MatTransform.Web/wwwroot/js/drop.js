/* Files that are chosen or dropped go off at once: <form data-drop> around a zone of the toolkit. A file may be dropped anywhere on the page. What is too much altogether is said before it
   travels, because the server would have to break off. data-files and data-size say how much is allowed, data-too-much what to say. */
(function () {
  'use strict';
  var form = document.querySelector('form[data-drop]');
  if (!form) { return; }
  var field = form.querySelector('input[type=file]');
  var zone = field.closest('.mat-dropzone');

  function send() {
    var files = Array.from(field.files);
    if (files.length === 0 || form.classList.contains('is-busy')) { return; }
    var size = files.reduce(function (sum, file) { return sum + file.size; }, 0);
    if (files.length > Number(form.dataset.files) || size > Number(form.dataset.size)) {
      field.value = '';
      window.MatUi.toast(form.dataset.tooMuch, { tone: 'danger' });
      return;
    }
    form.requestSubmit();
    form.classList.add('is-busy');
    form.querySelector('[data-drop-news]').textContent = form.dataset.busy;
  }

  field.addEventListener('change', send);

  function hasFiles(e) { return e.dataTransfer && Array.from(e.dataTransfer.types).includes('Files'); }

  // beside the zone the browser would open the file in place of the page
  document.addEventListener('dragover', function (e) {
    if (hasFiles(e)) { e.preventDefault(); zone.classList.add('is-drag'); }
  });
  document.addEventListener('dragleave', function (e) {
    if (!e.relatedTarget) { zone.classList.remove('is-drag'); }
  });
  document.addEventListener('drop', function (e) {
    if (!hasFiles(e) || zone.contains(e.target)) { return; }
    e.preventDefault();
    zone.classList.remove('is-drag');
    field.files = e.dataTransfer.files;
    send();
  });

  // back from the page behind it
  window.addEventListener('pageshow', function (e) {
    if (e.persisted) { form.classList.remove('is-busy'); form.querySelector('[data-drop-news]').textContent = ''; field.value = ''; }
  });
})();
