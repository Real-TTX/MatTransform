// Walks through MatTransform in a real browser: sets it up, signs out and in, changes the own account, signs out another device. Then it opens every page in German and
// English, at three widths, light and dark, and says what is wrong. Ends with 1 when something is.
//
//   MATTRANSFORM_URL     the running app, with an EMPTY database (default http://localhost:7130)
//   PLAYWRIGHT_CORE      folder of the package playwright-core (default: the one node finds)
//   HEADLESS_SHELL       path of Playwright's own headless shell (default: the one it installed itself). Never an installed browser.
//   MATTRANSFORM_SHOTS   folder for the pictures (default: none are taken)
'use strict';
const fs = require('fs');
const path = require('path');
const { chromium } = require(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const { inspect } = require('./look.js');

const HOME = (process.env.MATTRANSFORM_URL || 'http://localhost:7130').replace(/\/$/, '');
const SHOTS = process.env.MATTRANSFORM_SHOTS;
const ADMIN = { name: 'Ada Admin', email: 'Admin@example.com', password: 'Start12345' };
const OTHER_PASSWORD = 'Another-1-Password';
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

/** A picture of the whole page. The page scrolls inside of its frame, so the window grows for a moment, which would close an open menu. */
async function shoot(page, name, whole = true) {
  if (!SHOTS) return;
  const { width, height } = page.viewportSize();
  const all = await page.evaluate(() => Math.max(...[...document.querySelectorAll('html, .mat-main')].map(e => e.scrollHeight)));
  if (whole && all > height) await page.setViewportSize({ width, height: all });
  await page.screenshot({ path: path.join(SHOTS, `${name}.png`) });
  if (whole && all > height) await page.setViewportSize({ width, height });
}

async function fill(page, address, fields) {
  await page.goto(HOME + address);
  for (const [name, value] of Object.entries(fields)) await page.fill(`[name=${name}]`, value);
  await save(page);
}

const signIn = (page, email, password) => fill(page, '/login', { Email: email, Password: password });

/** Chooses an entry of a toolkit picker by its text, the way a person does. */
async function pick(page, name, text) {
  await page.locator('.mat-field', { has: page.locator(`[name="${name}"]`) }).locator('.mat-picker__trigger').click();
  await page.locator('[role=option]:visible', { hasText: text }).first().click();
}

/** Opens each page in both languages, at every width, light and dark. `state` holds the cookies of whoever looks. */
async function tour(browser, pages, state) {
  for (const [lang, locale] of Object.entries(LOCALES)) {
    for (const [width, screen] of Object.entries(SCREENS)) {
      const context = await browser.newContext({ ...screen, locale, storageState: state });
      const page = await open(context);
      if (state) await speak(page, lang);
      for (const [name, address, status = 200] of pages) {
        for (const colorScheme of ['light', 'dark']) {
          page.expectsErrors = status >= 400;
          await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
          const answer = await page.goto(HOME + address);
          if (answer.status() !== status) problems.push(`${address}: ${answer.status()}`);
          await page.evaluate(() => document.fonts.ready);
          const picture = `${name}-${lang}-${width}-${colorScheme}`;
          for (const text of await page.evaluate(inspect, lang)) problems.push(`${picture}: ${text}`);
          await shoot(page, picture);
        }
      }
      await context.close();
    }
  }
}

/** The language of the account counts more than that of the browser, so it is changed where a person changes it. */
async function speak(page, lang) {
  await page.goto(HOME + '/account');
  await pick(page, 'Language', { de: 'Deutsch', en: 'English' }[lang]);
  await save(page);
}

async function walk(browser) {
  const computer = await browser.newContext({ ...SCREENS[1440], locale: LOCALES.de });
  const page = await open(computer);
  await tour(browser, [['register', '/register']]);

  await page.goto(HOME + '/');
  check(at(page) === '/register', 'an empty installation leads to the first registration');
  await page.locator('form.mat-form button[type=submit]').click();
  check(await page.locator('.mat-field.is-invalid').count() === 3, 'an empty form is not sent and marks its three fields');
  await fill(page, '/register', { Name: ADMIN.name, Email: ADMIN.email, Password: 'short' });
  check((await page.locator('main').innerText()).includes('Mindestens 10 Zeichen'), 'a short password is refused at its field');
  await shoot(page, 'register-mistake-de-1440-light');
  await page.fill('[name=Password]', ADMIN.password);
  await save(page);
  check(at(page) === '/', 'the first person registers and stands on the start page');
  await page.goto(HOME + '/account');
  check((await page.locator('main').innerText()).includes('Verwalter'), 'the first person is the administrator');

  await page.click('.mat-user');
  await press(page, '#user-menu form button');
  check(at(page) === '/login', 'signing out leads to the sign-in');
  await page.goto(HOME + '/register');
  check(at(page) === '/login', 'nobody else can register');
  await tour(browser, [['login', '/login'], ['error-404', '/nothing', 404]]);

  await signIn(page, ADMIN.email, 'not the password');
  check((await page.locator('main').innerText()).includes('E-Mail oder Passwort falsch.'), 'a wrong password is told in one sentence');
  await shoot(page, 'login-mistake-de-1440-light');
  await page.goto(HOME + '/login?returnUrl=%2Fabout');
  await page.fill('[name=Email]', ADMIN.email.toUpperCase());
  await page.fill('[name=Password]', ADMIN.password);
  await page.click('[data-password-toggle]');
  check(await page.locator('[name=Password]').getAttribute('type') === 'text', 'the password can be shown');
  await save(page);
  check(at(page) === '/about', 'the address in other case signs in, and back to where it started');

  await account(browser, page);
  await tour(browser, [['start', '/'], ['account', '/account'], ['email', '/account/email'], ['password', '/account/password'], ['sessions', '/account/sessions'], ['about', '/about'],
    ['error-404-signed-in', '/nothing', 404]], await computer.storageState());
  await phone(browser, await computer.storageState());
  await offline(page);
  await computer.close();
}

/** What a person changes about the own account. */
async function account(browser, page) {
  const looks = async theme => await page.locator('[data-theme-set][aria-pressed=true]').getAttribute('data-theme-set') === theme
    && await page.evaluate(() => document.documentElement.dataset.theme === 'dark') === (theme === 'dark');
  await page.goto(HOME + '/account');
  await Promise.all([page.waitForResponse(answer => answer.url().endsWith('/account/theme')), page.click('[data-theme-set=dark]')]);
  await page.reload();
  check(await looks('dark'), 'the dark look is chosen at a click and stays');
  await Promise.all([page.waitForResponse(answer => answer.url().endsWith('/account/theme')), page.click('[data-theme-set=system]')]);
  await page.reload();
  check(await looks('system'), 'the look of the system comes back');

  await page.fill('[name=Name]', 'Ada Beispiel');
  await pick(page, 'Language', 'English');
  await save(page);
  check(await page.locator('.mat-toast', { hasText: 'Saved.' }).count() === 1 && (await page.locator('h1').innerText()) === 'My account', 'name and language are saved, and the page speaks English');
  await speak(page, 'de');

  await fill(page, '/account/email', { Email: 'ada@example.com', Password: 'wrong' });
  check((await page.locator('main').innerText()).includes('Das Passwort stimmt nicht.'), 'another address needs the password');
  await page.fill('[name=Password]', ADMIN.password);
  await save(page);
  check(at(page) === '/account' && (await page.locator('main').innerText()).includes('ada@example.com'), 'the address is changed');

  const second = await browser.newContext({ ...SCREENS[390], locale: LOCALES.de });
  const other = await open(second);
  await signIn(other, 'ada@example.com', ADMIN.password);
  await page.goto(HOME + '/account/sessions');
  check(await page.locator('tbody tr').count() === 2, 'both devices are in the list');
  await shoot(page, 'sessions-two-de-1440-light');
  await other.goto(HOME + '/account/sessions');
  await shoot(other, 'sessions-two-de-390-light');
  await press(page, 'tbody form button');
  await other.goto(HOME + '/');
  check(await page.locator('tbody tr').count() === 1 && at(other) === '/login', 'the other device is signed out');

  await signIn(other, 'ada@example.com', ADMIN.password);
  await fill(page, '/account/password', { Old: ADMIN.password, Password: OTHER_PASSWORD });
  await other.goto(HOME + '/');
  check(at(page) === '/account/password' && at(other) === '/login', 'a new password signs out every other device');
  await signIn(other, 'ada@example.com', OTHER_PASSWORD);
  check(at(other) === '/', 'the new password signs in');
  await other.click('[data-nav-toggle]');
  await other.click('.mat-user');
  await press(other, '#user-menu form button');
  await second.close();
}

/** The menu on a phone, which lies behind a button there. */
async function phone(browser, state) {
  const context = await browser.newContext({ ...SCREENS[390], locale: LOCALES.de, storageState: state, reducedMotion: 'reduce' });
  const page = await open(context);
  await speak(page, 'de');
  await page.goto(HOME + '/');
  await page.click('[data-nav-toggle]');
  await page.locator('.mat-nav__item').first().waitFor({ state: 'visible' });
  await shoot(page, 'menu-de-390-light', false);
  await page.click('.mat-user');
  check(await page.locator('#user-menu a[href="/account"]').isVisible(), 'the menu and the own account open on a phone');
  await page.waitForTimeout(300); // the menu fades in
  await shoot(page, 'user-menu-de-390-light', false);
  await context.close();
}

/** Without a network the app says so instead of the browser. */
async function offline(page) {
  await page.goto(HOME + '/');
  await page.evaluate(() => navigator.serviceWorker.ready);
  await page.waitForFunction(() => navigator.serviceWorker.controller);
  page.expectsErrors = true;
  await page.context().setOffline(true);
  await page.goto(HOME + '/about');
  check((await page.locator('main').innerText()).includes('Keine Verbindung zu MatTransform.'), 'without a network the offline page opens');
  await shoot(page, 'offline-de-1440-light');
  await Promise.all([page.waitForNavigation(), page.context().setOffline(false)]);
  check((await page.locator('h1').innerText()) === 'Über MatTransform', 'and the page comes back with the network');
  page.expectsErrors = false;
}

(async () => {
  if (SHOTS) fs.mkdirSync(SHOTS, { recursive: true });
  const browser = await chromium.launch(process.env.HEADLESS_SHELL ? { executablePath: process.env.HEADLESS_SHELL } : {});
  try {
    await walk(browser);
  } catch (error) {
    problems.push(`the walk stopped: ${error.stack}`);
  } finally {
    await browser.close();
  }

  console.log(problems.length ? `\n${problems.length} problems:\n${[...new Set(problems)].join('\n')}` : '\nAll is well.');
  process.exitCode = problems.length ? 1 : 0;
})();
