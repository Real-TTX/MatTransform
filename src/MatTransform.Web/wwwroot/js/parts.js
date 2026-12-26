/* Pages that the server draws again while somebody works in them. The server always answers with the whole page, and only the elements with data-part are exchanged, so nothing is built
   twice. What has been typed goes along each time.
     <button data-fetch>                                 sends its form this way
     <ul data-reorder data-sort="/url">                  sends the form after sorting; without data-sort the sorting counts as typing
     <div data-choose="/url">                            sends the form as soon as something is chosen in it
     <form data-live="/url" data-live-parts="a b">       asks for these parts a moment after the last key
     <form data-with="id">                               takes the fields of the other form along: a dialog belongs to the page below it
   The part "dialog" holds a dialog that opens by itself. */
(function () {
  'use strict';
  var REST = 250;
  var queue = Promise.resolve();
  var busy = 0;
  var timer = 0;
  var asking = null; // what was asked behind the typing and has no answer yet

  function dataOf(form, button) {
    var data = new FormData(form, button || undefined);
    var other = form.dataset.with && document.getElementById(form.dataset.with);
    if (other) {
      new FormData(other).forEach(function (value, name) { if (name !== '__RequestVerificationToken') { data.append(name, value); } });
    }
    return data;
  }

  function ask(url, data, signal) {
    return fetch(url, { method: 'POST', body: data, signal: signal }).then(function (answer) {
      if (answer.redirected) { window.location.assign(answer.url); return null; } // signed out in the meantime
      if (!answer.ok) { throw new Error(String(answer.status)); }
      return answer.text().then(function (html) { return new DOMParser().parseFromString(html, 'text/html'); });
    });
  }

  function part(page, name) { return page.querySelector('[data-part="' + name + '"]'); }

  function exchange(page, names) {
    names.forEach(function (name) {
      var there = part(document, name);
      var next = part(page, name);
      if (!there || !next) { return; }
      if (name === 'dialog') { showDialog(there, next); return; }
      var focus = there.contains(document.activeElement) ? document.activeElement.id : '';
      there.replaceChildren.apply(there, Array.from(next.childNodes));
      window.MatUi.refresh(there);
      if (focus) { (document.getElementById(focus) || there.querySelector('[data-focus]') || document.body).focus({ preventScroll: true }); }
    });
  }

  function showDialog(there, next) {
    var open = there.querySelector('dialog');
    var dialog = next.querySelector('dialog');
    if (!dialog) {
      if (open) { window.MatUi.dialog.close(open); }
      return;
    }
    if (open && open.open) { // stays where it is, only what stands in it is new
      open.className = dialog.className;
      open.replaceChildren.apply(open, Array.from(dialog.childNodes));
      window.MatUi.refresh(open);
      var first = open.querySelector('[aria-invalid="true"], [autofocus]') || open.querySelector('input:not([type=hidden]):not([disabled]), button');
      if (first) { first.focus(); }
      return;
    }
    there.replaceChildren(dialog);
    window.MatUi.refresh(there);
    window.MatUi.dialog.open(dialog);
  }

  function all() { return Array.from(document.querySelectorAll('[data-part]'), function (el) { return el.dataset.part; }); }

  /** One after the other: each begins with what the one before has left behind. */
  function act(form, url, button) {
    stopAsking();
    busy++;
    queue = queue.then(function () { return ask(url, dataOf(form, button)); }).then(function (page) { if (page) { exchange(page, all()); } }).catch(function () {
      window.MatUi.toast(document.documentElement.dataset.failed, { tone: 'danger' });
    }).then(function () { busy--; });
    return queue;
  }

  function stopAsking() {
    clearTimeout(timer);
    if (asking) { asking.abort(); asking = null; }
  }

  function typed(form) {
    if (!form || !form.dataset.live) { return; }
    stopAsking();
    timer = setTimeout(function () {
      if (busy) { queue.then(function () { typed(form); }); return; }
      if (!document.contains(form)) { return; }
      var mine = asking = new AbortController();
      ask(form.dataset.live, dataOf(form), mine.signal).then(function (page) {
        if (page && asking === mine) { asking = null; exchange(page, form.dataset.liveParts.split(' ')); }
      }).catch(function () { /* the next key asks again */ });
    }, REST);
  }

  // on the body: behind the check of the fields and the question before deleting, in front of what keeps a form from being sent twice
  document.body.addEventListener('submit', function (e) {
    if (e.defaultPrevented || !e.submitter || !e.submitter.hasAttribute('data-fetch')) { return; }
    e.preventDefault();
    act(e.target, e.submitter.getAttribute('formaction') || e.target.getAttribute('action'), e.submitter);
  });

  document.body.addEventListener('input', function (e) { typed(e.target.form); });
  document.body.addEventListener('change', function (e) {
    var chooser = e.target.closest('[data-choose]');
    if (chooser) { act(e.target.form, chooser.dataset.choose); } else { typed(e.target.form); }
  });
  document.body.addEventListener('mat:reorder', function (e) {
    var list = e.detail.list;
    var form = list.closest('form');
    if (list.dataset.sort) { act(form, list.dataset.sort); } else { typed(form); }
  });

  // a list of lines in a dialog that grows while it is filled in: <template data-line> beside the lines
  document.body.addEventListener('click', function (e) {
    var add = e.target.closest('[data-add-line]');
    var remove = e.target.closest('[data-remove-line]');
    if (add) {
      var lines = document.getElementById(add.dataset.addLine);
      lines.append(document.getElementById(add.dataset.addLine + '-new').content.cloneNode(true));
      lines.lastElementChild.querySelector('input').focus();
    } else if (remove) {
      var form = remove.form;
      var line = remove.closest('[data-line]');
      var beside = line.nextElementSibling || line.previousElementSibling;
      line.remove();
      if (beside) { beside.querySelector('input').focus(); }
      typed(form);
    }
  });
})();
