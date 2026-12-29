// The hands and eyes of the walk: opens pages, fills in and sends forms, takes pictures and collects what is wrong.
'use strict';
const path = require('path');
const { inspect } = require('./look.js');

const HOME = (process.env.MATTRANSFORM_URL || 'http://localhost:7130').replace(/\/$/, '');
const SHOTS = process.env.MATTRANSFORM_SHOTS;
const SCREENS = {
  1440: { viewport: { width: 1440, height: 900 } },
  820: { viewport: { width: 820, height: 1180 }, hasTouch: true },
  390: { viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true },
};
const LOCALES = { de: 'de-DE', en: 'en-GB' };

const problems = [];
function check(ok, text) {
  console.log((ok ? 'ok    ' : 'FAIL  ') + text);
  if (!ok) problems.push(text);
}

/** Everything the browser complains about counts. */
function listen(page) {
  const say = text => { if (!page.expectsErrors) problems.push(`${page.url()}: ${text}`); };
  page.on('console', message => { if (message.type() === 'error' || message.type() === 'warning') say(message.text()); });
  page.on('pageerror', error => say(error.message));
  page.on('requestfailed', request => { if (!/ERR_ABORTED/.test(request.failure()?.errorText || '')) say(`${request.url()} ${request.failure()?.errorText}`); });
  page.on('response', answer => { if (answer.status() >= 400) say(`${answer.status()} ${answer.url()}`); });
}

async function open(context) {
  const page = await context.newPage();
  listen(page);
  return page;
}

const at = page => new URL(page.url()).pathname;
const press = (page, selector) => Promise.all([page.waitForNavigation(), page.locator(selector).first().click()]);
const save = page => press(page, 'form.mat-form button[type=submit].mat-btn--primary');
const text = page => page.locator('main').innerText();
const told = async (page, words) => await page.locator('.mat-toast', { hasText: words }).count() === 1;
const focused = page => page.evaluate(() => document.activeElement.id || document.activeElement.className);

/** Presses a button that asks first, and says yes. */
async function confirm(page, selector, question, picture) {
  await page.locator(selector).first().click();
  const dialog = page.locator('.mat-dialog', { hasText: question });
  await dialog.waitFor();
  if (picture) {
    await page.waitForTimeout(300); // it fades in
    await shoot(page, picture, false);
  }
  await Promise.all([page.waitForNavigation(), dialog.locator(':is(.mat-btn--primary, .mat-btn--danger)').first().click()]);
}

/** A picture of the whole page. The page scrolls inside of its frame, so the window grows for a moment, which would close an open menu. */
async function shoot(page, name, whole = true) {
  if (!SHOTS) return;
  const { width, height } = page.viewportSize();
  const all = await page.evaluate(() => Math.max(...[...document.querySelectorAll('html, .mat-main')].map(e => e.scrollHeight)));
  if (whole && all > height) await page.setViewportSize({ width, height: all });
  await page.screenshot({ path: path.join(SHOTS, `${name}.png`) });
  if (whole && all > height) await page.setViewportSize({ width, height });
}

/** Opens an address, or a whole link, fills in the form and sends it. */
async function fill(page, address, fields) {
  await page.goto(address.startsWith('http') ? address : HOME + address);
  for (const [name, value] of Object.entries(fields)) await page.fill(`[name=${name}]`, value);
  await save(page);
}

const signIn = (page, email, password) => fill(page, '/login', { Email: email, Password: password });

/** Chooses an entry of a toolkit picker by its text, the way a person does. */
async function pick(page, name, text) {
  await page.locator('.mat-field', { has: page.locator(`[name="${name}"]`) }).locator('.mat-picker__trigger').click();
  await page.locator('[role=option]:visible', { hasText: text }).first().click();
}

/** The language of the account counts more than that of the browser, so it is changed where a person changes it. */
async function speak(page, lang) {
  await page.goto(HOME + '/account');
  await pick(page, 'Language', { de: 'Deutsch', en: 'English' }[lang]);
  await save(page);
}

/** Opens each page in both languages, at every width, light and dark. `state` holds the cookies of whoever looks; with `langs` it is for a person who speaks only these. */
async function tour(browser, pages, state, langs) {
  for (const lang of langs || Object.keys(LOCALES)) {
    for (const [width, screen] of Object.entries(SCREENS)) {
      const context = await browser.newContext({ ...screen, locale: LOCALES[lang], storageState: state });
      const page = await open(context);
      if (state && !langs) await speak(page, lang);
      for (const [name, address, status = 200] of pages) {
        for (const colorScheme of ['light', 'dark']) {
          page.expectsErrors = status >= 400;
          await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
          const answer = await page.goto(HOME + address);
          if (answer.status() !== status) problems.push(`${address}: ${answer.status()}`);
          await page.evaluate(() => document.fonts.ready);
          const picture = `${name}-${lang}-${width}-${colorScheme}`;
          await shoot(page, picture); // before the look, which scrolls
          for (const text of await page.evaluate(inspect, lang)) problems.push(`${picture}: ${text}`);
        }
      }
      await context.close();
    }
  }
}

/** Does something that makes the page ask the server, and waits until the answer stands there. */
async function answered(page, handler, act) {
  await Promise.all([page.waitForResponse(answer => answer.url().endsWith(`handler=${handler}`) && answer.ok()), act()]);
  await page.waitForTimeout(80);
}

/**
 * Closes the open dialog, with the keyboard when nothing else is said, and waits until the cursor is back on the page. The browser gives it back in an event of its own, and on a slow
 * computer that comes behind the next command: Enter would press what has opened the dialog.
 */
async function leave(page, act = () => page.keyboard.press('Escape')) {
  const closed = await page.evaluateHandle(() => {
    const dialog = [...document.querySelectorAll('dialog[open]')].pop();
    return { event: new Promise(done => dialog.addEventListener('close', () => setTimeout(done), { once: true })) };
  });
  await act();
  await closed.evaluate(one => one.event);
}

/** Moves a row with the keyboard: picks it up, goes there, puts it down. */
async function move(page, handle, key) {
  await page.focus(handle);
  for (const one of [' ', key, ' ']) await page.keyboard.press(one);
}

/** Opens the list of steps, chooses one, fills in its form and adds it. */
async function add(page, step, fields) {
  await answered(page, 'Catalog', () => page.click('#step-new'));
  await answered(page, 'Choose', () => page.click(`#step-dialog [value="${step}"]`));
  if (!fields) return;
  for (const [name, value] of Object.entries(fields)) await answered(page, 'Try', () => page.fill(`#step-dialog [name="${name}"]`, value));
  await answered(page, 'Put', () => page.click('#step-dialog .mat-btn--primary'));
}

/** Looks at an open dialog, or the `whole` page, at each width, light and dark, in the language of the page. */
async function lookAt(page, name, whole = false) {
  const lang = await page.evaluate(() => document.documentElement.lang);
  for (const [width, screen] of Object.entries(SCREENS)) {
    await page.setViewportSize(screen.viewport);
    for (const colorScheme of ['light', 'dark']) {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.waitForTimeout(150);
      const picture = `${name}-${lang}-${width}-${colorScheme}`;
      await shoot(page, picture, whole);
      for (const words of (await page.evaluate(inspect, lang)).filter(words => !words.startsWith('too small'))) problems.push(`${picture}: ${words}`);
    }
  }
  await page.setViewportSize(SCREENS[1440].viewport);
  await page.emulateMedia({ colorScheme: 'light', reducedMotion: 'reduce' });
}

module.exports = { HOME, SHOTS, SCREENS, LOCALES, problems, check, open, at, press, save, text, told, focused, confirm, shoot, fill, signIn, pick, speak, tour, answered, leave, move, add, lookAt };
