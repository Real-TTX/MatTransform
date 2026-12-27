/* Pages that the server draws again while somebody works in them. The server always answers with the whole page, and only the elements with data-part are exchanged, so nothing is built
   twice. What has been typed goes along each time.
     <button data-fetch>                                 sends its form this way
     <a data-fetch>                                      goes there this way, and the address of the page follows
     <ul data-reorder data-sort="/url">                  sends the form after sorting; without data-sort the sorting counts as typing
     <div data-choose="/url">                            sends the form as soon as something is chosen in it
     <form data-live="/url" data-live-parts="a b">       asks for these parts a moment after the last key
     <form data-with="id">                               takes the fields of the other form along: a dialog belongs to the page below it
   Changes run one after the other. What names a place in a list ([data-alone]) is not accepted while one is on its way: behind it the place may be another one. All other forms take the
   fields with data-now from the page as it is when their turn comes.
     data-ask on what has data-choose                    asks before; data-ask-title and data-ask-ok go with it
     data-scroll="name"                                  keeps its position as long as it has the same name
   Whoever has more to do after an exchange listens to "tf:drawn" and "tf:lost", see js/bench.js.
   data-keep on a part of the answer: the old one is better, it stays.
   The part "dialog" holds a dialog that opens by itself. data-back names what has the cursor once it is closed. */
(function () {
  'use strict';
  var REST = 250;
  var queue = Promise.resolve();
  var busy = 0;
  var timer = 0;
  var asking = null; // what was asked behind the typing and has no answer yet
  var turn = 0; // counts what somebody does: an answer to what was asked before that is too old
  var drawn = new Map(); // what the server has sent for each part

  function dataOf(form, button, alone) {
    var data = new FormData(form, button || undefined);
    if (!alone) { document.querySelectorAll('[data-now]').forEach(function (field) { if (data.has(field.name)) { data.set(field.name, field.value); } }); }
    var other = form.dataset.with && document.getElementById(form.dataset.with);
    if (other) {
      new FormData(other).forEach(function (value, name) { if (name !== '__RequestVerificationToken') { data.append(name, value); } });
    }
    return data;
  }

  /** Asks for a page; with data it sends a form. */
  function ask(url, data, signal) {
    return fetch(url, { method: data ? 'POST' : 'GET', body: data, signal: signal, headers: { 'X-Parts': '1' } }).then(function (answer) {
      if (answer.redirected) { // signed out in the meantime, or the place is gone
        if (tell('tf:lost', { url: answer.url })) { window.location.assign(answer.url); }
        return null;
      }
      if (!answer.ok) { throw new Error(String(answer.status)); }
      return answer.text().then(function (html) { return new DOMParser().parseFromString(html, 'text/html'); });
    });
  }

  /** False when somebody else takes care of it. */
  function tell(name, detail) { return document.dispatchEvent(new CustomEvent(name, { detail: detail, cancelable: true })); }

  function part(page, name) { return page.querySelector('[data-part="' + name + '"]'); }

  /** @param went where somebody has gone; nothing when the page has only changed */
  function exchange(page, names, went) {
    names.forEach(function (name) {
      var there = part(document, name);
      var next = part(page, name);
      if (!there || !next || next.dataset.keep === 'True') { return; }
      if (name === 'dialog') { showDialog(there, next); return; }
      there.className = next.className;
      if (inside(next) && inside(next) === inside(there)) { return; } // its parts take care of themselves
      var html = next.innerHTML.replace(/(name="__RequestVerificationToken"[^>]*value=")[^"]*/g, '$1');
      if (drawn.get(there) === html || isTyping(there)) { return; }
      drawn.set(there, html);
      var places = scrolled(there);
      var focus = there.contains(document.activeElement) ? document.activeElement : null;
      var line = focus ? lines(there).indexOf(focus.closest('[data-item-key]')) : -1;
      there.replaceChildren.apply(there, Array.from(next.childNodes));
      window.MatUi.refresh(there);
      scrolled(there).forEach(function (el, key) { if (places.has(key)) { el.scrollTop = places.get(key).at.top; el.scrollLeft = places.get(key).at.left; } });
      if (focus) { focusAgain(there, focus.id, line); }
    });
    tell('tf:drawn', { went: went });
  }

  /** The names of the parts in a part. */
  function inside(el) { return Array.from(el.querySelectorAll('[data-part]'), function (child) { return child.dataset.part; }).join(); }

  function isTyping(there) {
    var field = document.activeElement;
    return there.contains(field) && field.matches('input[type=text], textarea') && field.value !== field.defaultValue;
  }

  function scrolled(there) {
    var all = Array.from(there.querySelectorAll('[data-scroll]'));
    return new Map(all.map(function (el) { el.at = { top: el.scrollTop, left: el.scrollLeft }; return [el.dataset.scroll, el]; }));
  }

  function lines(list) { return Array.from(list.querySelectorAll('[data-item-key]')); }

  /** The same button; when its line is gone the one of the next line, and without any line whatever adds one. */
  function focusAgain(there, id, line) {
    var left = lines(there);
    var beside = line >= 0 && left[Math.min(line, left.length - 1)];
    var next = (id && document.getElementById(id)) || (beside && beside.querySelector('button')) || there.querySelector('[data-focus] button');
    if (next) { next.focus({ preventScroll: true }); }
  }

  // the toolkit gives the cursor back to the button that has opened the dialog, but that one has been exchanged since
  document.addEventListener('close', function (e) {
    var there = e.target.closest('[data-part="dialog"]');
    var back = there && document.getElementById(there.dataset.back);
    if (back) { back.focus(); }
  }, true);

  function showDialog(there, next) {
    there.dataset.back = next.dataset.back;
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
  function act(form, url, by) {
    var alone = !!(by || form).closest('[data-alone]');
    if (alone && busy) { return queue; }
    return run(function () { return ask(url, dataOf(form, by && by.matches('button') ? by : null, alone)); });
  }

  function run(begin, went) {
    stopAsking();
    turn++;
    busy++;
    document.body.classList.add('is-busy');
    queue = queue.then(begin).then(function (page) { if (page) { exchange(page, all(), went); } }).catch(function (error) {
      var words = document.documentElement.dataset;
      if (tell('tf:lost', { status: Number(error.message) || 0 })) { window.MatUi.toast(error.message === '413' ? words.tooLarge : words.failed, { tone: 'danger' }); }
    }).then(function () {
      busy--;
      if (!busy) { document.body.classList.remove('is-busy'); }
    });
    return queue;
  }

  /** Shows another place. Whoever clicks on through a list only waits for the last one. */
  function go(url, back) {
    var mine = turn + 1;
    return run(function () { return turn === mine ? ask(url) : null; }, back ? 'back' : 'on');
  }

  /** Looks how the page stands by now. The answer counts only when nobody has done anything since. */
  function look(url) {
    var mine = turn;
    return ask(url).then(function (page) { if (page && turn === mine && !busy) { exchange(page, all().filter(function (name) { return name !== 'dialog'; })); } });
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
      ask(form.dataset.live, dataOf(form, null, true), mine.signal).then(function (page) {
        if (page && asking === mine) { asking = null; exchange(page, form.dataset.liveParts.split(' ')); }
      }).catch(function () { /* the next key asks again */ });
    }, REST);
  }

  // on the body: behind the check of the fields and the question before deleting, in front of what keeps a form from being sent twice
  document.body.addEventListener('submit', function (e) {
    if (e.defaultPrevented) { return; }
    if (!e.submitter && e.target.dataset.choose) { e.preventDefault(); return; } // Enter in its only field: that has just been a choice
    if (!e.submitter || !e.submitter.hasAttribute('data-fetch')) { return; }
    e.preventDefault();
    act(e.target, e.submitter.getAttribute('formaction') || e.target.getAttribute('action'), e.submitter);
  });

  document.body.addEventListener('click', function (e) {
    var link = e.target.closest('a[data-fetch]');
    if (!link || e.defaultPrevented || e.button || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) { return; }
    e.preventDefault();
    go(link.href);
  });

  document.body.addEventListener('input', function (e) { typed(e.target.form); });
  document.body.addEventListener('change', function (e) {
    var chooser = e.target.closest('[data-choose]');
    if (chooser) { choose(chooser, e.target); } else { typed(e.target.form); }
  });
  function choose(chooser, field) {
    var words = chooser.dataset;
    if (!words.ask) { act(field.form, words.choose); return; }
    window.MatUi.confirm(words.ask, { title: words.askTitle, ok: words.askOk }).then(function (yes) {
      if (yes) { act(field.form, words.choose); return; }
      field.value = field.defaultValue;
      window.MatUi.refresh(chooser);
    });
  }

  document.body.addEventListener('mat:reorder', function (e) {
    var list = e.detail.list;
    var form = list.closest('form');
    if (list.dataset.sort) { act(form, list.dataset.sort, list); } else { typed(form); }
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

  window.TfParts = { go: go, look: look };
})();
