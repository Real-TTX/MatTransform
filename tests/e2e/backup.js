// Backups: made at a click, brought back step by step, one profile as a file, how long deliveries stay. Something is changed in between, so that there is something to restore.
'use strict';
const fs = require('fs');
const { HOME, check, at, press, text, told, confirm, shoot, pick, speak, tour } = require('./hands.js');

const FIELD = '.tf-drop input[type=file]';

/** Presses what downloads a file and gives back its name and its content. */
async function fetched(page, selector) {
  const [download] = await Promise.all([page.waitForEvent('download'), page.locator(selector).first().click()]);
  return { name: download.suggestedFilename(), mimeType: 'application/json', buffer: fs.readFileSync(await download.path()) };
}

async function send(page, file) {
  await page.goto(HOME + '/settings/backup');
  await Promise.all([page.waitForURL(/\?sent=/), page.setInputFiles(FIELD, file)]);
}

/** The numbers of a row of the table: new, different, same, only here. */
const row = async (page, name) => (await page.locator('.tf-restore tbody tr', { hasText: name }).locator('td.mat-num').allInnerTexts()).map(cell => Number(cell.replace(/\D/g, '')));

/** `page` is that of the administrator. */
async function backup(browser, page) {
  const state = await page.context().storageState();
  const look = async pages => {
    await tour(browser, pages, state);
    await speak(page, 'de');
  };
  await speak(page, 'de');
  await page.goto(HOME + '/settings/backup');
  check((await text(page)).includes('Noch keine Sicherung'), 'there is no backup before the first night');
  await look([['backup-none', '/settings/backup']]);
  await page.goto(HOME + '/settings/backup');
  await press(page, '#make');
  check(await told(page, 'Sicherung gemacht.') && await page.locator('#backups tbody tr').count() === 1, 'a backup is made at a click');
  const file = await fetched(page, '#backups a[download]');
  const inside = JSON.parse(file.buffer);
  check(/^mattransform-\d{8}-\d{6}-manual\.json$/.test(file.name) && inside.app === 'MatTransform' && !file.buffer.includes('ada@example.com'), 'it can be downloaded, and nobody is in it');

  await send(page, file);
  check((await text(page)).includes('Hier ist schon alles wie in der Sicherung.') && await page.locator('#do').count() === 0, 'nothing has changed, so there is nothing to restore');
  await page.goto(HOME + '/profiles');
  await press(page, 'main a[href^="/profiles/"]');
  const profile = at(page);
  const name = await page.locator('h1').innerText();
  const one = await fetched(page, '#file');
  check(one.name === `Profil ${name}.json` && JSON.parse(one.buffer).profiles.length === 1, 'a profile can be saved as a file');
  await confirm(page, '#delete', `„${name}“ löschen?`);
  await page.goto(HOME + '/targets');
  await press(page, 'main a[href^="/targets/"]');
  const target = at(page);
  await page.goto(HOME + target + '/details');
  await page.fill('[name=Description]', 'Vorläufig');
  await press(page, 'form.mat-form .mat-btn--primary');

  await send(page, file);
  check((await row(page, 'Profile'))[0] === 1 && (await row(page, 'Ziele'))[0] === 0 && (await row(page, 'Ziele'))[1] === 1, 'the page says that one profile is new and one target is different');
  check((await page.locator('.tf-restore').innerText()).includes(`Neu: ${name}`), 'and what they are called');
  const { pathname, search } = new URL(page.url());
  await look([['restore', pathname + search]]);
  await send(page, file);
  await confirm(page, '#do', 'Sicherung zurückspielen?', 'restore-question-de-1440-light');
  check(at(page) === '/settings/backup' && await told(page, 'Zurückgespielt: 1 neu, 1 geändert.'), 'it is restored after a question');
  check((await page.locator('#backups').innerText()).includes('Vor dem Zurückspielen'), 'and what was here before is backed up');
  await page.goto(HOME + '/profiles');
  await press(page, `main a:has-text("${name}")`);
  check(at(page) !== profile && (await page.locator('#versions').innerText()).includes('aus einer Sicherung'), 'the profile is there again, with its versions');

  await send(page, one);
  check(at(page) === '/profiles/file' && (await page.locator('h1').innerText()) === name && (await text(page)).includes('Hier ist schon alles wie in der Datei.'), 'the file of one profile leads to the page for it');
  await page.goto(HOME + '/profiles');
  await press(page, `main a:has-text("${name}")`);
  await confirm(page, '#delete', `„${name}“ löschen?`);
  await look([['profile-file', '/profiles/file']]);
  await page.goto(HOME + '/profiles/file');
  await Promise.all([page.waitForURL(/\/profiles\/file\?/), page.setInputFiles(FIELD, one)]);
  check((await page.locator('h1').innerText()) === `Profil „${name}“ übernehmen?`, 'a profile can be taken over from a file');
  const taken = new URL(page.url());
  await look([['profile-take', taken.pathname + taken.search]]);
  await page.goto(taken.href);
  await confirm(page, '#do', `Profil „${name}“ übernehmen?`);
  check(/^\/profiles\/\d+$/.test(at(page)) && await told(page, 'Übernommen.') && (await page.locator('h1').innerText()) === name, 'and its page opens');

  await send(page, { ...file, buffer: file.buffer.subarray(0, file.buffer.length / 2) });
  check((await text(page)).includes('Die Sicherung ist beschädigt.') && await page.locator('#do').count() === 0, 'half a file is refused');
  await shoot(page, 'restore-damaged-de-1440-light');

  await page.goto(HOME + '/settings/backup');
  await pick(page, 'Keep', 'Die letzten 100');
  await press(page, '#keep button[type=submit]');
  check(await told(page, 'Gespeichert.') && await page.locator('[name=Keep]').inputValue() === '100', 'how many deliveries stay is saved');
  for (let i = 0; i < 4; i++) await press(page, '#make');
  check(await page.locator('#backups tbody tr').count() === 5 && (await page.locator('#all').innerText()).includes('Alle 7 zeigen'), 'five of them are shown, and the way to all');
  await look([['backup', '/settings/backup'], ['backup-all', '/settings/backup?all=true']]);
  await page.goto(HOME + '/settings/backup');
  await confirm(page, '#backups tbody form button', 'Sicherung löschen?', 'backup-question-de-1440-light');
  check(await told(page, 'Sicherung gelöscht.'), 'a backup is deleted after a question');
}

module.exports = { backup };
