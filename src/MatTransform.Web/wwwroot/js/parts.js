/* Pages that the server draws again while somebody works in them. The server always answers with the whole page, and only the elements with data-part are exchanged, so nothing is built
   twice. What has been typed goes along each time.
     <button data-fetch>                                 sends its form this way
     <a data-fetch>                                      goes there this way, and the address of the page follows
     <ul data-reorder data-sort="/url">                  sends the form after sorting; without data-sort the sorting counts as typing
     <div data-choose="/url">                            sends the form as soon as something is chosen in it
     <form data-live="/url" data-live-parts="a b">       asks for these parts a moment after the last key
     <form data-with="id">                               takes the fields of the other form along: a dialog belongs to the page below it
     <button data-fetch data-opens>                      opens a dialog: of several clicks only the last one counts
   Changes run one after the other. Each one takes along what stood in the form when somebody clicked, and only the fields with data-now from the page as it is when its turn comes. So a line
   of a list has to be named by what it is, never by its place.
   Without a connection a change waits and is sent again with X-Again. That is safe where the server refuses a change to something that has moved on; js/bench.js decides whether to wait.
   data-refused on an element of the answer: nothing was stored. Whoever has clicked on something behind it stays, and sees why.
     data-ask on what has data-choose                    asks before; data-ask-title and data-ask-ok go with it
     data-scroll="name"                                  keeps its position as long as it has the same name
   Whoever has more to do after an exchange listens to "tf:drawn" and "tf:lost", see js/bench.js.
   data-keep on a part of the answer: the old one is better, it stays.
   A part that holds others is left alone while it holds the same ones. With data-whole all of it is exchanged.
   The part "dialog" holds a dialog that opens by itself. data-back names what has the cursor once it is closed, or when the button that was pressed is gone. */
(function () {
  'use strict';
  var REST = 250;
  var PATIENCE = 5000;
  var LONGEST = 60000;
  var NO_ANSWER = [0, 502, 503, 504];
  var queue = Promise.resolve();
  var busy = 0;
  var timer = 0;
  var asking = null; // what was asked behind the typing and has no answer yet
  var turn = 0; // counts what somebody does: an answer to what was asked before that is too old
  var drawn = new Map(); // what the server has sent for each part
  var unsaved = 0; // changes that have no answer yet
  var refusals = 0;
  var opening = 0; // counts the clicks that open a dialog
  var again = null; // ends the waiting for the connection

  function dataOf(form, button) {
    var data = new FormData(form, button || undefined);
    var other = form.dataset.with && document.getElementById(form.dataset.with);
    if (other) {
      new FormData(other).forEach(function (value, name) { if (name !== '__RequestVerificationToken') { data.append(name, value); } });
    }
    return data;
  }

  function renew(data) {
    document.querySelectorAll('[data-now]').forEach(function (field) { if (data.has(field.name)) { data.set(field.name, field.value); } });
    return data;
  }

  /** Asks for a page; with data it sends a form. */
  function ask(url, data, signal, isAgain) {
    var headers = { 'X-Parts': '1' };
    if (isAgain) { headers['X-Again'] = '1'; }
    return fetch(url, { method: data ? 'POST' : 'GET', body: data, signal: signal, headers: headers }).then(function (answer) {
      if (answer.redirected) { // signed out in the meantime, or the place is gone
        if (tell('tf:lost', { url: answer.url, unsaved: unsaved > 0 })) { window.location.assign(answer.url); }
        return null;
      }
      if (!answer.ok) { throw new Error(String(answer.status)); }
      return answer.text().then(function (html) { return new DOMParser().parseFromString(html, 'text/html'); });
    });
  }

  function statusOf(error) { return Number(error.message) || 0; }

  /** Asks until there is an answer, if somebody tells people that it takes longer. @param wanted false when nobody waits for it any more */
  function insist(url, data, wanted, isAgain) {
    return ask(url, data, AbortSignal.timeout(LONGEST), isAgain).catch(function (error) {
      if (!NO_ANSWER.includes(statusOf(error)) || tell('tf:lost', { status: 0, unsaved: unsaved > 0 })) { throw error; }
      return rest().then(function () { return wanted() ? insist(url, data, wanted, true) : null; });
    });
  }

  /** A few seconds, or shorter when the network is back or somebody does not want to wait. */
  function rest() {
    return new Promise(function (done) {
      var end = again = function () {
        again = null;
        window.removeEventListener('online', end);
        clearTimeout(late);
        done();
      };
      var late = setTimeout(end, PATIENCE);
      window.addEventListener('online', end);
    });
  }

  /** False when somebody else takes care of it. */
  function tell(name, detail) { return document.dispatchEvent(new CustomEvent(name, { detail: detail, cancelable: true })); }

  function part(page, name) { return page.querySelector('[data-part="' + name + '"]'); }

  /** @param went where somebody has gone; nothing when the page has only changed */
  function exchange(page, names, went) {
    var hadCursor = document.activeElement !== document.body;
    names.forEach(function (name) {
      var there = part(document, name);
      var next = part(page, name);
      if (!there || !next || next.dataset.keep === 'True') { return; }
      if (name === 'dialog') { showDialog(there, next); return; }
      there.className = next.className;
      if (inside(next) && inside(next) === inside(there) && !('whole' in there.dataset)) { return; } // its parts take care of themselves
      var html = next.innerHTML.replace(/(name="__RequestVerificationToken"[^>]*value=")[^"]*/g, '$1');
      if (drawn.get(there) === html || isTyping(there)) { return; }
      drawn.set(there, html);
      var places = scrolled(there);
      var focus = there.contains(document.activeElement) ? document.activeElement : null;
      var held = focus && focus.closest('[data-item-key]');
      var line = lines(there).indexOf(held);
      var nth = held ? Array.from(held.querySelectorAll('button')).indexOf(focus) : -1;
      there.replaceChildren.apply(there, Array.from(next.childNodes));
      window.MatUi.refresh(there);
      scrolled(there).forEach(function (el, key) { if (places.has(key)) { el.scrollTop = places.get(key).at.top; el.scrollLeft = places.get(key).at.left; } });
      if (focus) { focusAgain(there, focus.id, held && held.dataset.itemKey, nth, line); }
    });
    var place = part(page, 'dialog');
    var back = place && document.getElementById(place.dataset.back);
    if (back && hadCursor && document.activeElement === document.body) { back.focus(); } // the button that was pressed is gone
    tell('tf:drawn', { went: went });
  }

  /** The names of the parts in a part. */
  function inside(el) { return Array.from(el.querySelectorAll('[data-part]'), function (child) { return child.dataset.part; }).join(); }

  function isTyping(there) {
    var field = document.activeElement;
    return there.contains(field) && field.matches('input[type=text], textarea') && field.value !== field.defaultValue && field.value !== field.sent;
  }

  function scrolled(there) {
    var all = Array.from(there.querySelectorAll('[data-scroll]'));
    return new Map(all.map(function (el) { el.at = { top: el.scrollTop, left: el.scrollLeft }; return [el.dataset.scroll, el]; }));
  }

  function lines(list) { return Array.from(list.querySelectorAll('[data-item-key]')); }

  /** The same button, wherever its line stands now; when that is gone the one of the next line, and without any line whatever adds one. */
  function focusAgain(there, id, key, nth, line) {
    var left = lines(there);
    var same = key && left.find(function (one) { return one.dataset.itemKey === key; });
    var beside = line >= 0 && left[Math.min(line, left.length - 1)];
    var next = (same && same.querySelectorAll('button')[nth]) || (id && document.getElementById(id)) || (beside && beside.querySelector('button')) || there.querySelector('[data-focus] button');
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
      open.id = dialog.id; // another dialog can take its place
      open.setAttribute('aria-labelledby', dialog.getAttribute('aria-labelledby'));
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

  /**
   * Sends a form, one after the other: each begins with what the one before has left behind.
   * @param by what somebody has used: a button, a list that was sorted, a field
   * @param undo puts back what the browser has changed on its own
   */
  function act(form, url, by, undo) {
    var data = dataOf(form, by.matches('button') ? by : null);
    var field = document.activeElement;
    if (form.contains(field) && field.matches('input, textarea')) { field.sent = field.value; }
    var opens = by.hasAttribute('data-opens') ? ++opening : 0;
    var there = form.closest('[data-part]');
    var dialog = form.closest('dialog');
    if (dialog && dialog.classList.contains('is-waiting')) { return queue; } // twice on the same button
    if (dialog) { dialog.classList.add('is-waiting'); }
    if (!opens) { unsaved++; }
    return run(by, function () {
      if (opens && opens !== opening) { return null; }
      return insist(url, renew(data), function () { return true; }).then(function (page) {
        if (there) { drawn.delete(there); } // it may show something that the server has never sent
        if (page && page.querySelector('[data-refused="True"]')) { refusals++; }
        if (!page && undo) { undo(); }
        return page;
      });
    }, undefined, function () {
      if (!opens) { unsaved--; }
      if (dialog) { dialog.classList.remove('is-waiting'); }
    });
  }

  function run(by, begin, went, end) {
    stopAsking();
    turn++;
    busy++;
    document.body.classList.add('is-busy');
    if (by) { by.classList.add('is-sent'); }
    queue = queue.then(begin).then(function (page) { if (page) { exchange(page, all(), went); } }).catch(failed).then(function () {
      busy--;
      if (end) { end(); }
      if (by) { by.classList.remove('is-sent'); }
      if (!busy) { document.body.classList.remove('is-busy'); }
    });
    return queue;
  }

  /** The page has to show what the server has: a listener can name the address for that. */
  function failed(error) {
    var words = document.documentElement.dataset;
    var lost = { status: statusOf(error), unsaved: unsaved > 0 };
    refusals++;
    if (!tell('tf:lost', lost)) { return null; }
    var show = lost.home ? ask(lost.home).then(function (page) {
      if (!page) { return; }
      drawn.clear();
      exchange(page, all().filter(function (name) { return name !== 'dialog'; }));
    }) : Promise.resolve();
    return show.catch(function () { /* the message is all there is */ }).then(function () {
      window.MatUi.toast(lost.status === 413 ? words.tooLarge : lost.text || words.failed, { tone: 'danger' });
    });
  }

  /** Shows another place. Whoever clicks on through a list only waits for the last one. */
  function go(url, back, by) {
    var mine = turn + 1;
    var before = refusals;
    function wanted() { return turn === mine && refusals === before; }
    return run(by, function () { return wanted() ? insist(url, null, wanted) : null; }, back ? 'back' : 'on');
  }

  /** Looks how the page stands by now. The answer counts only when nobody has done anything since. False when there was none. */
  function look(url) {
    var mine = turn;
    return ask(url).then(function (page) {
      if (page && turn === mine && !busy) { exchange(page, all().filter(function (name) { return name !== 'dialog' && name !== 'message' && name !== 'said'; })); }
      return !!page;
    });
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
      ask(form.dataset.live, renew(dataOf(form)), mine.signal).then(function (page) {
        if (page && asking === mine) { asking = null; exchange(page, form.dataset.liveParts.split(' ')); }
      }).catch(function () { /* the next key asks again */ });
    }, REST);
  }

  // on the body: behind the check of the fields and the question before deleting, in front of what keeps a form from being sent twice
  document.body.addEventListener('submit', function (e) {
    if (e.defaultPrevented) { return; }
    if (!e.submitter && e.target.dataset.choose) { e.preventDefault(); return; } // Enter in its only field: that has just been a choice
    if (!e.submitter || !e.submitter.hasAttribute('data-fetch')) { if (unsaved) { e.preventDefault(); later(e.target, e.submitter); } return; }
    e.preventDefault();
    act(e.target, e.submitter.getAttribute('formaction') || e.target.getAttribute('action'), e.submitter);
  });

  /** A form that leaves the page waits for what is still on its way: otherwise it would save what stood there before that. */
  function later(form, by) {
    var before = refusals;
    if (by) { by.classList.add('is-sent'); }
    queue.then(function () {
      if (by) { by.classList.remove('is-sent'); }
      var button = by && (document.contains(by) ? by : document.getElementById(by.id)); // the page may have been drawn anew since
      var now = document.contains(form) ? form : button && button.form;
      if (refusals === before && now && !(button && button.disabled)) { now.requestSubmit(button || undefined); }
    });
  }

  document.body.addEventListener('click', function (e) {
    var link = e.target.closest('a[data-fetch]');
    if (!link || e.defaultPrevented || e.button || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) { return; }
    e.preventDefault();
    go(link.href, false, link);
  });

  // any other link leaves the page, and with it what is still on its way
  document.body.addEventListener('click', function (e) {
    var link = e.target.closest('a[href]:not([data-fetch], [target], [download], [href^="#"])');
    if (!link || !unsaved || e.defaultPrevented || e.button || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) { return; }
    e.preventDefault();
    var before = refusals;
    link.classList.add('is-sent');
    queue.then(function () {
      link.classList.remove('is-sent');
      if (refusals === before) { window.location.assign(link.href); }
    });
  });
  window.addEventListener('beforeunload', function (e) { if (unsaved) { e.preventDefault(); } });

  document.body.addEventListener('input', function (e) { typed(e.target.form); });
  document.body.addEventListener('change', function (e) {
    var chooser = e.target.closest('[data-choose]');
    if (chooser) { choose(chooser, e.target); } else { typed(e.target.form); }
  });
  function choose(chooser, field) {
    var words = chooser.dataset;
    var by = field.closest('.mat-field') || field;
    function undo() { field.form.reset(); }
    if (!words.ask) { act(field.form, words.choose, by, undo); return; }
    window.MatUi.confirm(words.ask, { title: words.askTitle, ok: words.askOk }).then(function (yes) {
      if (yes) { act(field.form, words.choose, by, undo); } else { undo(); }
    });
  }

  document.body.addEventListener('mat:reorder', function (e) {
    var list = e.detail.list;
    var form = list.closest('form');
    if (!list.dataset.sort) { typed(form); return; }
    var lines = Array.from(list.children).filter(function (line) { return line !== e.detail.item; });
    act(form, list.dataset.sort, list, function () { list.insertBefore(e.detail.item, lines[e.detail.from] || null); });
  });

  // a list of lines in a dialog that grows while it is filled in: <template data-line> beside the lines
  document.body.addEventListener('click', function (e) {
    var add = e.target.closest('[data-add-line]');
    var remove = e.target.closest('[data-remove-line]');
    if (add) {
      var lines = document.getElementById(add.dataset.addLine);
      lines.append(document.getElementById(add.dataset.addLine + '-new').content.cloneNode(true));
      lines.lastElementChild.querySelector('input, select').focus();
    } else if (remove) {
      var form = remove.form;
      var line = remove.closest('[data-line]');
      var beside = line.nextElementSibling || line.previousElementSibling;
      line.remove();
      if (beside) { beside.querySelector('input, select').focus(); }
      typed(form);
    }
  });

  // a button that types for somebody: <button data-fill="Name" data-value="words">
  document.body.addEventListener('click', function (e) {
    var fill = e.target.closest('[data-fill]');
    if (!fill) { return; }
    var input = fill.form.elements[fill.dataset.fill];
    input.value = fill.dataset.value;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.focus();
  });

  /** Does not wait any longer for the connection. False when nothing is waiting. */
  function hurry() {
    if (!again) { return false; }
    again();
    return true;
  }

  window.TfParts = { go: go, look: look, hurry: hurry };
})();
