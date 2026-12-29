// Walks through MatTransform in a real browser: sets it up, signs out and in, changes the own account, signs out other devices, brings price lists, teaches one of them its fields, exports files and
// downloads them, lets the next lists of a supplier go out by themselves, answers for a column with a new name, compares and restores versions, builds a file and a rule, leaves rows out, makes a backup and restores it, takes a profile from a file, begins a morning with three lists that wait and three that have gone out, connects the mail, invites others, sends what cannot be taken. On the way it opens every page in German and English, at three widths, light and dark, and says what is wrong. Ends with 1 when something is.
//
//   MATTRANSFORM_URL     the running app, with an EMPTY database (default http://localhost:7130)
//   PLAYWRIGHT_CORE      folder of the package playwright-core (default: the one node finds)
//   HEADLESS_SHELL       path of Playwright's own headless shell (default: the one it installed itself). Never an installed browser.
//   MATTRANSFORM_SHOTS   folder for the pictures (default: none are taken)
'use strict';
const fs = require('fs');
const { chromium } = require(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const { inspect } = require('./look.js');
const { backup } = require('./backup.js');
const { deliveries } = require('./deliveries.js');
const { known } = require('./known.js');
const { morning } = require('./morning.js');
const { output } = require('./output.js');
const { people } = require('./people.js');
const { rules } = require('./rules.js');
const { targets } = require('./targets.js');
const { workbench } = require('./workbench.js');
const { HOME, SHOTS, SCREENS, LOCALES, problems, check, open, at, press, save, text, told, focused, confirm, shoot, fill, signIn, pick, speak, tour } = require('./hands.js');

const ADMIN = { name: 'Ada Admin', email: 'Admin@example.com', password: 'Start12345' };
const OTHER_PASSWORD = 'Another-1-Password';
const LONG = { name: 'Dr. Bernadette-Charlotte von Beispielhausen-Musterfeld', email: 'bernadette-charlotte.von-beispielhausen-musterfeld@a-rather-long-company-name.example.com' };

async function walk(browser) {
  const computer = await browser.newContext({ ...SCREENS[1440], locale: LOCALES.de });
  const page = await open(computer);
  await tour(browser, [['register', '/register']]);

  await page.goto(HOME + '/');
  check(at(page) === '/register', 'an empty installation leads to the first registration');
  await page.locator('form.mat-form button[type=submit]').click();
  check(await page.locator('.mat-field.is-invalid').count() === 3, 'an empty form is not sent and marks its three fields');
  await fill(page, '/register', { Name: ADMIN.name, Email: ADMIN.email, Password: 'short' });
  check((await text(page)).includes('Mindestens 10 Zeichen'), 'a short password is refused at its field');
  await shoot(page, 'register-mistake-de-1440-light');
  await page.fill('[name=Password]', ADMIN.password);
  await save(page);
  check(at(page) === '/', 'the first person registers and stands on the start page');
  await page.goto(HOME + '/account');
  check((await text(page)).includes('Verwalter'), 'the first person is the administrator');

  await page.click('.mat-user');
  await press(page, '#user-menu form button');
  check(at(page) === '/login', 'signing out leads to the sign-in');
  await page.goto(HOME + '/register');
  check(at(page) === '/login', 'nobody else can register');
  await tour(browser, [['login', '/login'], ['error-404', '/nothing', 404]]);

  await signIn(page, ADMIN.email, 'not the password');
  check((await text(page)).includes('E-Mail oder Passwort falsch.'), 'a wrong password is told in one sentence');
  await shoot(page, 'login-mistake-de-1440-light');
  await page.goto(HOME + '/login?returnUrl=%2Fabout');
  await page.fill('[name=Email]', ADMIN.email.toUpperCase());
  await page.fill('[name=Password]', ADMIN.password);
  await page.click('[data-password-toggle]');
  check(await page.locator('[name=Password]').getAttribute('type') === 'text', 'the password can be shown');
  await save(page);
  check(at(page) === '/about', 'the address in other case signs in, and back to where it started');

  await account(browser, page);
  const other = await browser.newContext({ ...SCREENS[390], locale: LOCALES.de }); // so that there is something to sign out in the list of devices
  await signIn(await open(other), 'ada@example.com', OTHER_PASSWORD);
  await tour(browser, [['account', '/account'], ['email', '/account/email'], ['password', '/account/password'], ['sessions', '/account/sessions'], ['about', '/about'],
    ['error-404-signed-in', '/nothing', 404]], await computer.storageState());
  await phone(browser, await computer.storageState());
  await deliveries(browser, page);
  await workbench(browser, page);
  await output(browser, page);
  await known(browser, page);
  await rules(browser, page);
  await targets(browser, page);
  await backup(browser, page);
  await morning(browser, page);
  await everybodyElse(browser, page);
  await other.close();
  await people(browser, page);
  await longName(browser, page);
  await refusals(page);
  await offline(browser, await computer.storageState());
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
  check(await told(page, 'Saved.') && (await page.locator('h1').innerText()) === 'My account', 'name and language are saved, and the page speaks English');
  await speak(page, 'de');

  await page.focus('.mat-tab');
  await page.keyboard.press('Tab');
  check(await page.evaluate(() => /inset/.test(getComputedStyle(document.activeElement).boxShadow)) && (await focused(page)).startsWith('mat-tab'), 'the ring around a tab lies inside and is not cut off');
  await page.goto(HOME + '/account/email');
  check(await focused(page) === 'Email', 'the cursor stands in the new address');
  await fill(page, '/account/email', { Email: 'ada@example.com', Password: 'wrong' });
  check((await text(page)).includes('Das Passwort stimmt nicht.') && await focused(page) === 'Password', 'another address needs the password, and the cursor stands there');
  await page.fill('[name=Password]', ADMIN.password);
  await save(page);
  check(at(page) === '/account' && (await text(page)).includes('ada@example.com'), 'the address is changed');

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
  check(await page.locator('tbody tr').count() === 1 && at(other) === '/login' && await told(page, 'ist abgemeldet.'), 'the other device is signed out, and the page says which one');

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

/** Signs out every other device at once, after a question. */
async function everybodyElse(browser, page) {
  await speak(page, 'de');
  await page.goto(HOME + '/account/sessions');
  await confirm(page, 'form.mat-actions button', 'Alle anderen Geräte abmelden?', 'sessions-question-de-1440-light');
  check(await page.locator('tbody tr').count() === 1 && await told(page, 'Alle anderen Geräte sind abgemeldet.'), 'after a question all other devices are signed out');
  check((await focused(page)).includes('mat-table-wrap'), 'and one goes on in the list');
}

/** Somebody with a long name and a long address: both can be read in the menu. */
async function longName(browser, page) {
  await fill(page, '/account', { Name: LONG.name });
  await fill(page, '/account/email', { Email: LONG.email, Password: OTHER_PASSWORD });
  for (const width of [1440, 390]) {
    const context = await browser.newContext({ ...SCREENS[width], locale: LOCALES.de, storageState: await page.context().storageState(), reducedMotion: 'reduce' });
    const own = await open(context);
    await own.goto(HOME + '/');
    if (width === 390) await own.click('[data-nav-toggle]');
    await own.click('.mat-user');
    await own.waitForTimeout(300);
    // no finger gets to what lies behind the open menu
    for (const words of (await own.evaluate(inspect, 'de')).filter(words => !words.startsWith('too small'))) problems.push(`the menu with a long name, ${width}: ${words}`);
    await shoot(own, `user-menu-long-de-${width}-light`, false);
    check((await own.locator('h1').innerText()).endsWith(', Bernadette-Charlotte'), `the greeting leaves out the title, ${width}`);
    await context.close();
  }
}

/** What the app cannot take ends on a page from where one gets on. */
async function refusals(page) {
  page.expectsErrors = true;
  for (const [name, words, spoil] of [
    ['error-400', 'Das hat nicht geklappt', () => { document.querySelector('main [name=__RequestVerificationToken]').value = 'old'; }],
    ['error-413', 'Das ist zu groß', () => { const field = document.querySelector('[name=Name]'); field.removeAttribute('maxlength'); field.value = 'x'.repeat(5e6); }],
  ]) {
    await page.goto(HOME + '/account');
    await page.evaluate(spoil);
    await save(page);
    check((await text(page)).includes(words), `${name}: "${words}"`);
    await shoot(page, `${name}-de-1440-light`);
    await press(page, 'main .mat-btn--primary');
    check(at(page) === '/account' && (await page.locator('h1').innerText()) === 'Mein Konto', 'and the button opens the page again');
  }
  page.expectsErrors = false;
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

/** Without a network the app says so instead of the browser. In a window of its own: a service worker that has rested is woken without being told that there is no network,
    so the worker is asked first whether it knows. */
async function offline(browser, state) {
  const context = await browser.newContext({ ...SCREENS[1440], locale: LOCALES.de, storageState: state });
  const page = await open(context);
  await page.goto(HOME + '/');
  await page.evaluate(() => navigator.serviceWorker.ready);
  await page.waitForFunction(() => navigator.serviceWorker.controller);
  page.expectsErrors = true;
  const [worker] = context.serviceWorkers();
  let knows = false;
  for (let i = 0; i < 20 && !knows; i++) {
    await context.setOffline(true);
    knows = await worker.evaluate(() => fetch('/api/health', { cache: 'no-store' }).then(() => false, () => true));
  }
  check(knows, 'the network is gone for the service worker too');
  await page.goto(HOME + '/about');
  check((await text(page)).includes('Keine Verbindung zu MatTransform.'), 'without a network the offline page opens');
  await shoot(page, 'offline-de-1440-light');
  await Promise.all([page.waitForNavigation(), context.setOffline(false)]);
  check((await page.locator('h1').innerText()) === 'Über MatTransform', 'and the page comes back with the network');
  await context.close();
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
