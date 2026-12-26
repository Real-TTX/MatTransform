// How others come in: invited with a link that is copied or mailed, with a new password, with a second factor. And what the administrator sees of it.
'use strict';
const fs = require('fs');
const { createHmac } = require('crypto');
const { smtp } = require('./smtp.js');
const { HOME, SCREENS, LOCALES, check, open, at, press, save, text, told, focused, confirm, shoot, fill, signIn, speak, tour } = require('./hands.js');

const PASSWORD = 'Guest-1-Password';
const NEW_PASSWORD = 'Guest-2-Password';

/** What an authenticator app shows. A code works once, so the second one is that of the next half minute. */
function codeOf(key, ahead = 0) {
  const bits = [...key].map(letter => 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(letter).toString(2).padStart(5, '0')).join('');
  const step = Buffer.alloc(8);
  step.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30000) + ahead));
  const hash = createHmac('sha1', Buffer.from(bits.match(/.{8}/g).map(byte => parseInt(byte, 2)))).update(step).digest();
  return String((hash.readUInt32BE(hash[19] & 15) & 0x7fffffff) % 1e6).padStart(6, '0');
}

const linkIn = mail => /https?:\/\/\S+/.exec(mail)[0];
const pill = async page => (await page.locator('main .mat-pill').first().innerText()).trim();

async function invite(page, name, email, role) {
  await page.goto(HOME + '/settings/people/invite');
  await page.fill('[name=Name]', name);
  await page.fill('[name=Email]', email);
  if (role) await page.locator('label', { has: page.locator(`[name=Role][value=${role}]`) }).click();
  await save(page);
}

/** Makes the window of a computer as narrow as a phone for a picture. */
async function shootNarrow(page, name) {
  await page.setViewportSize(SCREENS[390].viewport);
  await page.waitForTimeout(400); // the menu slides away
  await shoot(page, name);
  await page.setViewportSize(SCREENS[1440].viewport);
}

async function signOut(page) {
  await page.goto(HOME + '/');
  await page.click('.mat-user');
  await press(page, '#user-menu form button');
}

/** Everything about the others. `page` is that of the administrator. */
async function people(browser, page) {
  const post = await smtp();
  try {
    await byLink(browser, page);
    await connect(page, post);
    const carl = await byMail(browser, page, post, 'Carl Beispiel', 'carl@example.com', 'de');
    const dora = await byMail(browser, page, post, 'Dora Example', 'dora@example.com', 'en');
    await forgotten(carl.page, post);
    await secondFactor(carl);
    await secondFactor(dora);
    await outside(browser, page, post);
    await onePerson(page, carl.page);
    await stuck(page, post);
    await log(page);
    await tour(browser, [['connections', '/settings/connections'], ['mail', '/settings/connections/mail'], ['people', '/settings/people'], ['invite', '/settings/people/invite'],
      ['person', '/settings/people/' + carl.id], ['log', '/settings/log'], ['log-problems', '/settings/log?show=Problems'], ['system', '/settings/system'],
      ['two-factor', '/account/two-factor']], await page.context().storageState());
    await speak(page, 'de');
    await fill(page, '/settings/connections/mail', {});
    check((await post.next('ada@example.com')).length > 0, 'the mail can be checked again without typing the password');
    await page.goto(HOME + '/settings/connections/mail');
    await confirm(page, 'main .mat-btn--danger', 'Mail trennen?', 'mail-question-de-1440-light');
    check(await pill(page) === 'Aus', 'the mail is disconnected again');
    await carl.page.context().close();
    await dora.page.context().close();
  } finally {
    post.close();
  }
}

/** Without a mail server the link is copied and handed over. */
async function byLink(browser, page) {
  await page.goto(HOME + '/settings');
  check(at(page) === '/settings/connections' && await pill(page) === 'Aus', 'the settings begin with the connections, and there is no mail yet');
  await page.goto(HOME + '/settings/people/invite');
  check(await focused(page) === 'Name' && await page.locator('[name=Role]:checked').getAttribute('value') === 'Checker', 'the form for inviting begins at the name, with the usual role');
  await invite(page, 'Berta Beispiel', 'berta@example.com');
  const link = await page.locator('#once-link').innerText();
  check((await text(page)).includes('Schick Berta Beispiel diesen Link.') && link.startsWith(HOME + '/invitation/'), 'without mail the link stands there to be handed over');
  await page.context().grantPermissions(['clipboard-read', 'clipboard-write'], { origin: HOME });
  await page.locator('[data-copy="#once-link"]').click();
  check(await page.evaluate(() => navigator.clipboard.readText()) === link, 'the button copies it');
  await shoot(page, 'people-link-de-1440-light');
  await shootNarrow(page, 'people-link-de-390-light');
  await press(page, 'main a[href="/settings/people"]');
  check(await page.locator('#once-link').count() === 0 && (await text(page)).includes('berta@example.com'), 'it stands there once, the invitation is in the list');

  const context = await browser.newContext({ ...SCREENS[1440], locale: LOCALES.de });
  const guest = await open(context);
  await fill(guest, link, { Password: PASSWORD });
  check(at(guest) === '/' && await guest.locator('.mat-nav a[href="/settings"]').count() === 0, 'the invited person is in and sees no settings');
  guest.expectsErrors = true;
  await guest.goto(HOME + '/settings/people');
  check((await text(guest)).includes('Verwalter'), 'and is refused when asking for them');
  await shoot(guest, 'error-403-de-1440-light');
  await context.close();
}

async function connect(page, post) {
  await page.goto(HOME + '/settings/system');
  check(await page.locator('#Address').inputValue() === HOME, 'the address for links is filled in already');
  await fill(page, '/settings/system', { Address: 'https://prices.example.com?x=1' });
  check((await text(page)).includes('Gib eine Adresse wie') && await focused(page) === 'Address', 'an address that is none is refused at its field');

  await tour(page.context().browser(), [['mail-first', '/settings/connections/mail']], await page.context().storageState(), ['de']);
  const fields = { Host: '127.0.0.1', UserName: 'post', Password: 'secret', From: 'prices@example.com' };
  await fill(page, '/settings/connections/mail', { ...fields, Port: '1' });
  check(at(page) === '/settings/connections/mail' && await page.locator('#Host-error').innerText() !== '', 'a server that does not answer is not saved');
  await shoot(page, 'mail-mistake-de-1440-light');
  post.refuse('ada@example.com', '550 nobody here');
  await fill(page, '/settings/connections/mail', { ...fields, Port: String(post.port) });
  check((await text(page)).includes('nimmt ada@example.com nicht an'), 'when the server does not know the own address, the page says so');
  await shoot(page, 'mail-own-address-de-1440-light');
  await shootNarrow(page, 'mail-own-address-de-390-light');
  post.refuse('ada@example.com', '250 ok');
  await fill(page, '/settings/connections/mail', { ...fields, Port: String(post.port) });
  check(await pill(page) === 'Verbunden' && await told(page, 'Eine Probe ging an ada@example.com.'), 'the mail is connected');
  check((await post.next('ada@example.com')).length > 0, 'the test mail has arrived');
  await page.goto(HOME + '/settings/system');
  check(await page.locator('#Address').inputValue() === HOME && !(await text(page)).includes('Noch nicht gespeichert'), 'the address for links is saved with it');
  await fill(page, '/settings/connections/mail', { Host: 'localhost' });
  check((await text(page)).includes('Gib das Passwort ein.'), 'the stored password does not go to another server');
}

/** With a mail server the link is mailed. The person sets up the account in the own language. */
async function byMail(browser, page, post, name, email, lang) {
  await invite(page, name, email, 'Editor');
  check(await page.locator('#once-link').count() === 0 && await told(page, `Die Einladung an ${email} ist unterwegs.`), `${name}: the invitation goes out by mail`);
  const link = linkIn(await post.next(email));
  if (lang === 'de') await tour(browser, [['invitation', link.slice(HOME.length)]]);
  const context = await browser.newContext({ ...SCREENS[1440], locale: LOCALES[lang] });
  const guest = await open(context);
  await fill(guest, link, { Password: PASSWORD });
  await guest.goto(HOME + '/account');
  check((await text(guest)).includes(email), `${name}: the mailed link leads in`);
  await page.goto(HOME + '/settings/people?q=' + email);
  const id = /\d+$/.exec(await page.locator('tbody a').first().getAttribute('href'))[0];
  return { page: guest, email, id, lang };
}

async function forgotten(page, post) {
  await signOut(page);
  await page.goto(HOME + '/login');
  await press(page, 'a[href="/forgot"]');
  await fill(page, '/forgot', { Email: 'nobody@example.com' });
  const answer = await text(page);
  await fill(page, '/forgot', { Email: 'carl@example.com' });
  check(await text(page) === answer && answer.includes('Schau in dein Postfach.'), 'the page answers the same whether there is an account or not');
  await shoot(page, 'forgot-sent-de-1440-light');
  const link = linkIn(await post.next('carl@example.com'));
  await tour(page.context().browser(), [['reset', link.slice(HOME.length)]]);
  await fill(page, link, { Password: NEW_PASSWORD });
  check(at(page) === '/' && await told(page, 'Dein neues Passwort gilt.'), 'the link leads to a new password, and one is in');
  await fill(page, '/account/password', { Old: NEW_PASSWORD, Password: PASSWORD });
}

async function secondFactor({ page, email, lang }) {
  await page.goto(HOME + '/account/two-factor');
  await save(page);
  const key = await page.locator('.tf-key [data-copy]').getAttribute('data-copy');
  await tour(page.context().browser(), [['two-factor-setup', '/account/two-factor?setup=true']], await page.context().storageState(), [lang]);
  await page.locator('.mat-otp__box').first().click();
  await page.keyboard.type(codeOf(key));
  await save(page);
  const codes = await page.locator('#codes code').allInnerTexts();
  check(codes.length === 10, `${email}: the first code turns the second factor on, and ten recovery codes stand there`);
  await shoot(page, `two-factor-codes-${lang}-1440-light`);
  await shootNarrow(page, `two-factor-codes-${lang}-390-light`);
  const [file] = await Promise.all([page.waitForEvent('download'), page.click('a[download]')]);
  const path = await file.path();
  check(codes.every(code => fs.readFileSync(path, 'utf8').includes(code)), 'the file has the same codes');
  await press(page, 'main a[href="/account/two-factor"]:not([download])');
  check(await page.locator('#codes').count() === 0 && await pill(page) === { de: 'An', en: 'On' }[lang], 'and then they are gone');

  await signOut(page);
  await fill(page, '/login?returnUrl=%2Fabout', { Email: email, Password: PASSWORD });
  check(at(page) === '/login/code' && (await focused(page)).startsWith('Code'), 'after the password the page asks for the code');
  await tour(page.context().browser(), [['code', '/login/code'], ['code-recovery', '/login/code?recovery=true']], await page.context().storageState(), [lang]);
  await page.goto(HOME + '/login/code?returnUrl=%2Fabout');
  await page.locator('.mat-otp__box').first().click();
  await Promise.all([page.waitForNavigation(), page.keyboard.type('000000')]);
  check(at(page) === '/login/code' && await page.locator('.mat-field.is-invalid').count() === 1, 'a wrong code is refused');
  await shoot(page, `code-mistake-${lang}-1440-light`);
  await page.locator('.mat-otp__box').first().click();
  await Promise.all([page.waitForNavigation(), page.keyboard.type(codeOf(key, 1))]);
  check(at(page) === '/about', 'the last digit of the right one sends it, and one stands where one wanted to go');

  await signOut(page);
  await signIn(page, email, PASSWORD);
  await fill(page, '/login/code?recovery=true', { Code: codes[4] });
  check(at(page) === '/', 'a recovery code works without the phone');
}

/** What somebody sees who is not signed in. */
async function outside(browser) {
  await tour(browser, [['forgot', '/forgot'], ['forgot-sent', '/forgot?sent=true'], ['reset-old', '/reset?token=old'], ['invitation-old', '/invitation/old']]);
}

/** The administrator helps with a lost phone and password, and blocks somebody. */
async function onePerson(page, theirs) {
  const name = 'Carl Beispiel';
  await page.goto(HOME + '/settings/people?q=carl@');
  check(await page.locator('tbody tr').count() === 1, 'the search finds a person by the address');
  await press(page, 'tbody a');
  const address = page.url();
  await page.fill('[name=Name]', 'Not saved yet');
  await confirm(page, 'button[formaction*=TurnOffTwoFactor]', 'Zweiten Faktor ausschalten?');
  check(await told(page, 'Der zweite Faktor ist aus.'), 'the second factor of somebody who has lost the phone is turned off');
  await press(page, 'button[formaction*=NewPassword]');
  const link = await page.locator('#once-link').innerText();
  check(link.startsWith(HOME + '/reset?token='), 'a link for a new password stands there to be handed over');
  check(await page.locator('[name=Name]').inputValue() === 'Not saved yet', 'and what was typed before is still there');
  await page.fill('[name=Name]', name);
  await shoot(page, 'person-link-de-1440-light');
  await shootNarrow(page, 'person-link-de-390-light');
  await fill(theirs, link, { Password: NEW_PASSWORD });
  check(at(theirs) === '/', 'the person is in with it');

  await page.goto(address);
  await page.locator('label', { has: page.locator('[name=Disabled][type=checkbox]') }).click();
  await save(page);
  check((await page.locator('tbody tr', { hasText: name }).innerText()).includes('Gesperrt'), 'somebody is blocked');
  await theirs.goto(HOME + '/');
  check(at(theirs) === '/login', 'and is out at once');
  await page.goto(address);
  await page.locator('label', { has: page.locator('[name=Disabled][type=checkbox]') }).click();
  await save(page);

  await invite(page, 'Emil Beispiel', 'emil@example.com');
  await page.locator('tbody tr', { hasText: 'emil@example.com' }).locator('button').click();
  await page.locator('.mat-dialog', { hasText: 'Einladung zurückziehen?' }).waitFor();
  await press(page, '.mat-dialog .mat-btn--danger');
  check(!(await text(page)).includes('emil@example.com'), 'an invitation is withdrawn');
  await page.goto(address);
  await page.locator('main .mat-btn--danger').click();
  await page.locator('.mat-dialog', { hasText: `${name} entfernen?` }).waitFor();
  await page.waitForTimeout(300); // it fades in
  await shoot(page, 'person-question-de-1440-light', false);
  await page.keyboard.press('Escape');
  await invite(page, 'Falk Beispiel', 'falk@example.com', 'Viewer'); // so that the list shows one that waits
}

/** Two invitations whose mail does not get out: one the server does not want, and one it takes later. */
async function stuck(page, post) {
  post.refuse('frieda@example.com', '550 nobody here');
  post.refuse('gustav@example.com', '451 come back later');
  await invite(page, 'Frieda Beispiel', 'frieda@example.com');
  await invite(page, 'Gustav Beispiel', 'gustav@example.com');
  const row = name => page.locator('tbody tr', { hasText: name });
  for (let i = 0; i < 30 && await page.locator('main .mat-pill', { hasText: 'Mail' }).count() < 2; i++) {
    await page.waitForTimeout(300);
    await page.reload();
  }

  check((await row('Frieda').innerText()).includes('Mail ging nicht raus') && (await row('Gustav').innerText()).includes('Mail wartet'), 'the list says which mail does not get out');
  await row('Frieda').locator('button[aria-label*=Link]').click();
  await page.locator('#once-link').waitFor();
  check((await text(page)).includes('Schick Frieda Beispiel diesen Link.') && !(await row('Frieda').innerText()).includes('Mail ging nicht raus'), 'and offers a link in its place');
  await shoot(page, 'people-handed-de-1440-light');
  await invite(page, 'Frieda Beispiel', 'frieda@example.com'); // so that the pictures of the list have one of each
  await page.waitForTimeout(1500);
}

async function log(page) {
  await page.goto(HOME + '/settings/log');
  const all = await text(page);
  check(['Carl Beispiel', 'Ada Beispiel', 'MatTransform'].every(word => all.includes(word)), 'the log says who has done what');
  await press(page, '.mat-seg a[href*=Problems]');
  check((await text(page)).includes('Wiederherstellungscode') && await page.locator('.mat-item').count() < 10, 'the problems alone are fewer');
  const [file] = await Promise.all([page.waitForEvent('download'), page.click('a[download]')]);
  check(file.suggestedFilename() === 'protokoll.csv', 'the log is downloaded');
}

module.exports = { people };
