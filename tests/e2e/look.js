// Looks at a page the way a person would and says what is wrong with it: too wide, cut off, weak contrast, small for a finger, the wrong language.
'use strict';

/** Runs inside of the page. Returns a list of sentences, an empty one when all is well. */
function inspect(lang) {
  const found = [];
  const root = document.documentElement;
  const seen = e => {
    const box = e.getBoundingClientRect();
    const style = getComputedStyle(e);
    return e.checkVisibility() && box.width > 2 && box.height > 2 && style.visibility !== 'hidden' && style.opacity !== '0' && box.right > 0 && box.left < innerWidth;
  };
  const label = e => `${e.tagName.toLowerCase()}.${String(e.className?.baseVal ?? e.className).split(' ')[0]} "${(e.innerText || e.getAttribute('aria-label') || '').trim().slice(0, 40)}"`;
  /** Whether a finger that comes down 20 px beside the middle still hits it; what lies around a button to make it larger counts. */
  const hits = e => {
    e.scrollIntoView({ block: 'center', behavior: 'instant' });
    const box = e.getBoundingClientRect();
    return [-20, 20].every(aside => {
      const there = document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2 + aside);
      return e.contains(there) || e.closest('label')?.contains(there);
    });
  };
  /** What may be pushed sideways: a table, a row of tabs, a file as it is. */
  const SIDEWAYS = '.mat-table-wrap,.mat-tabs,[role=tablist],.tf-preview__text,.tf-preview__table,.tf-raw,.tf-rows,.tf-result,.tf-out__table';
  /** Whether a frame around it hides its end. */
  const leaves = e => {
    const right = e.getBoundingClientRect().right;
    for (let at = e.parentElement; at && !at.matches(SIDEWAYS); at = at.parentElement) {
      const frame = at.getBoundingClientRect();
      if (frame.width > 2 && getComputedStyle(at).overflowX !== 'visible' && right > frame.right + 1) return true; // a smaller one is only for screen readers
      if (getComputedStyle(at).position === 'fixed') return false; // it lies above everything around it
    }
    return false;
  };
  // the menu stands still and the page scrolls beside it, so its width counts, not only that of the document
  for (const e of document.querySelectorAll('html, .mat-main')) {
    if (e.scrollWidth > e.clientWidth + 1) found.push(`${e.scrollWidth} px wide where ${e.clientWidth} fit: ${e.tagName.toLowerCase()}`);
  }

  // no button leaves its row, and the one that deletes stands away from the others, also where the letters are wider than here
  const buttons = [...document.querySelectorAll('.mat-btn-row > .mat-btn, .mat-actions > .mat-btn')].filter(seen);
  for (const spacing of ['', '.12em']) {
    for (const e of buttons) e.style.letterSpacing = spacing;
    for (const e of buttons) {
      const right = e.parentElement.getBoundingClientRect().right - parseFloat(getComputedStyle(e.parentElement).paddingRight);
      const off = right - e.getBoundingClientRect().right;
      if (off < -2) found.push(`leaves its row${spacing && ' with wider letters'}: ${label(e)}`);
      else if (off > 2 && e.matches('.mat-btn-row__spacer ~ .mat-btn--danger')) found.push(`not at the right${spacing && ' with wider letters'}: ${label(e)}`);
    }
  }
  for (const e of buttons) e.style.letterSpacing = '';

  const colour = value => {
    const parts = (value.match(/[\d.]+/g) || []).map(parseFloat);
    const [r, g, b, a = 1] = parts;
    if (value.startsWith('color(srgb')) return [r * 255, g * 255, b * 255, a];
    return value.startsWith('rgb') ? [r, g, b, a] : null;
  };
  const over = (top, under) => [0, 1, 2].map(i => top[i] * top[3] + under[i] * (1 - top[3])).concat(1);
  const light = c => {
    const [r, g, b] = c.map(v => (v / 255 <= 0.03928 ? v / 255 / 12.92 : ((v / 255 + 0.055) / 1.055) ** 2.4));
    return 0.2126 * r + 0.7152 * g + 0.0722 * b;
  };
  const behind = e => {
    const layers = [];
    for (let at = e; at; at = at.parentElement) {
      const style = getComputedStyle(at);
      const c = colour(style.backgroundColor);
      if (style.backgroundImage !== 'none' || !c) return null; // a gradient is looked at by eye
      if (c[3] > 0) layers.push(c);
      if (c[3] === 1) return layers.reverse().reduce((under, top) => over(top, under));
    }
    return null;
  };

  const walk = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  const done = new Set();
  for (let node; (node = walk.nextNode());) {
    const e = node.parentElement;
    const text = node.textContent.trim();
    if (!text || done.has(e) || e.closest('script,style,svg,option,[hidden],[aria-hidden=true],.mat-skip,.mat-sr-only,.is-placeholder') || !seen(e)) continue;
    done.add(e);
    const style = getComputedStyle(e);
    if (parseFloat(style.fontSize) === 0) continue; // only a dot of it is to be seen, the words are for a screen reader
    const isShort = e.scrollWidth > e.clientWidth + 1 && style.overflowX === 'hidden' && style.display !== 'inline' && !e.closest('.tf-file-name'); // the name of a file is meant to be shortened in the middle
    if (isShort || leaves(e)) found.push(`cut off: ${label(e)}`);
    if (e.getBoundingClientRect().right > innerWidth + 1 && !e.closest(SIDEWAYS)) found.push(`runs out of the window: ${label(e)}`);
    if (/^[A-Z][A-Za-z]+\.[A-Z][A-Za-z.]+$/.test(text)) found.push(`the key of a text: ${text}`);
    const back = behind(e);
    const front = colour(style.color);
    if (back && front && !e.closest(':disabled,[aria-disabled=true]')) {
      const [a, b] = [light(over(front, back)), light(back)].sort((x, y) => y - x);
      const size = parseFloat(style.fontSize);
      const ratio = (a + 0.05) / (b + 0.05);
      if (ratio < (size >= 24 || (size >= 18.6 && +style.fontWeight >= 700) ? 3 : 4.5)) found.push(`contrast ${ratio.toFixed(2)}: ${label(e)}`);
    }
  }

  for (const e of document.querySelectorAll('button, a[href], input:not([type=hidden]), select, textarea, summary')) {
    if (!seen(e) || e.closest('[aria-hidden=true],.mat-skip')) continue;
    const name = e.getAttribute('aria-label') || e.innerText.trim() || e.labels?.length || e.getAttribute('title');
    if (!name) found.push(`has no name: ${label(e)}`);
    if (matchMedia('(pointer: coarse)').matches && !e.disabled && !hits(e)) found.push(`too small for a finger: ${label(e)}`);
  }

  const attributes = ['aria-label', 'placeholder', 'title', 'data-tip', 'data-toast'];
  const words = [document.title, document.body.innerText, ...attributes.flatMap(name => [...document.querySelectorAll(`[${name}]`)].map(e => e.getAttribute(name)))].join(' ');
  const foreign = lang === 'en' ? /\b(und|oder|nicht|der|die|das|wird|dein|deine|Speichern|Abmelden|Passwort|Konto|Bitte)\b/g : /\b(the|and|or|not|with|your|Save|Sign|Password|Account|Please)\b/g;
  const wrong = [...new Set(words.match(foreign) || [])];
  if (wrong.length) found.push(`words of the other language: ${wrong.join(', ')}`);
  if (root.lang !== lang) found.push(`lang is ${root.lang}, not ${lang}`);
  return [...new Set(found)];
}

module.exports = { inspect };
