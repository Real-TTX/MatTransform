// A supplier who comes again: the next list goes out by itself, a column with a new name is asked for once, a strange list waits. Then the page of the profile: versions, a copy, deleting.
'use strict';
const { HOME, check, SCREENS, LOCALES, open, at, press, fill, text, told, confirm, shoot, speak, tour, answered } = require('./hands.js');
const { send, calm, go } = require('./workbench.js');

const FIELD = '.tf-drop input[type=file]';
const MONTHS = ['januar', 'februar', 'maerz', 'april', 'mai', 'juni', 'juli', 'august'];

/** The list of a month. The prices rise a little, as they do. In row `slip` the comma stands in the wrong place. */
function list(month, { rows = 40, from = 1, price = 'EK netto', times = 1, slip = 0 } = {}) {
  const lines = [`Bestellnummer;Bezeichnung;Marke;${price};VPE;Währung;MwSt.;Farbton`];
  for (let row = from; row < from + rows; row++) {
    const net = ((50 + row) * (1 + MONTHS.indexOf(month) / 100) * (row === slip ? 10 : times)).toLocaleString('de-DE', { minimumFractionDigits: 2, maximumFractionDigits: 2, useGrouping: false });
    lines.push([`PF-${2000 + row}`, `Wandfarbe ${row}`, 'Pellin', net, row % 5 + 1, 'EUR', '19 %', row % 2 ? 'weiß' : 'grau'].join(';'));
  }
  return { name: `pellin_farben_${month}.csv`, mimeType: 'text/csv', buffer: Buffer.from('\uFEFF' + lines.join('\r\n')) };
}

const pill = page => page.locator('.tf-title .mat-pill').innerText();
const reasons = page => page.locator('#reasons').innerText();

/** The first list makes the profile. */
async function first(page) {
  await page.goto(HOME + '/import');
  await Promise.all([page.waitForURL(/\/import\/\d+$/), page.setInputFiles(FIELD, list('januar'))]);
  await page.fill('[name=Name]', 'Pellin Farben');
  await press(page, 'form:has([name=Name]) button[type=submit]');
  await calm(page);
  await go(page, '#station-4');
  check(await page.locator('#ask-false').isChecked(), 'the last station says what happens next time: a list like the last one goes out by itself');
  await Promise.all([page.waitForURL(/\/deliveries\/\d+$/), page.click('#next')]);
  await page.waitForFunction(() => !document.querySelector('main .mat-pill--info'));
  check(await pill(page) === 'Ausgegeben', 'the first list goes out at a click');
  const link = await page.locator('.mat-page__sub a').getAttribute('href');
  check(/^\/profiles\/\d+$/.test(link), 'the page of a delivery leads to its profile');
  return link;
}

/** Nobody has to do anything for the second one. */
async function second(browser, page) {
  await send(page, list('februar'));
  check(await pill(page) === 'Ausgegeben' && await page.locator('.tf-files a').count() > 0, 'the second list of the supplier goes out without a click');
  check((await page.locator('.mat-timeline').innerText()).includes('Als Pellin Farben erkannt') && (await page.locator('.mat-timeline').innerText()).includes('von selbst ausgegeben'), 'and its history says how');
  check((await page.locator('#alone').innerText()).includes('Von selbst ausgegeben, wie letztes Mal.'), 'the page says that nobody has pressed a button');
  await tour(browser, [['delivery-alone', at(page)], ['deliveries-alone', '/deliveries'], ['home-alone', '/']], await page.context().storageState());
  await speak(page, 'de');
  await page.goto(HOME + '/');
  check(/PellinFarbenvonselbst·40Artikel[^.]*pellin_farben_februar\.csv/.test((await page.locator('#written').innerText()).replace(/\s/g, '')), 'the start page says what has gone out, from which file, and that nobody did it');
}

/** A column with a new name. */
async function question(browser, page, profile) {
  const delivery = await send(page, list('maerz', { price: 'Netto-EK' }));
  check(await pill(page) === 'Spalte fehlt' && (await text(page)).includes('Die Spalte „EK netto“ fehlt. Ist es „Netto-EK“?'), 'a list with a renamed column waits and asks');
  await page.goto(HOME + '/');
  await press(page, `a[href="${delivery}/question"]`);
  check((await page.locator('h1').innerText()) === 'Ist „Netto-EK“ jetzt das Feld „Preis netto“?', 'the start page leads to the question');
  const card = await page.locator('.tf-asked').innerText();
  check(/51,00/.test(await page.locator('.tf-sides > div').nth(1).innerText()) || card.includes('Netto-EK'), 'what stood in the old column stands beside the new one');
  check(await page.locator('[value=Always]').isChecked(), 'and what was found is chosen already');
  await tour(browser, [['question', at(page)], ['delivery-question', delivery], ['home-question', '/']], await page.context().storageState());
  await speak(page, 'de');
  await page.goto(`${HOME}${delivery}/question`);
  await page.locator('label', { has: page.locator('[value=Other]') }).click();
  check(await page.locator('.tf-asked__other').isVisible(), 'another column can be looked up');
  await press(page, 'form.mat-form .mat-btn--primary');
  check((await page.locator('.tf-asked .mat-error').innerText()).length > 0, 'without one there is nothing to go on with, and the page says so');
  await tour(browser, [['delivery-question-again', delivery]], await page.context().storageState(), ['de']);
  await page.goto(`${HOME}${delivery}/question`);
  await press(page, 'form.mat-form .mat-btn--primary');
  await page.waitForFunction(() => !document.querySelector('main .mat-pill--info'));
  check(await pill(page) === 'Ausgegeben', 'after the answer the list goes out');
  await page.goto(HOME + profile);
  check((await page.locator('.tf-title').innerText()).includes('Fassung 2') && (await page.locator('#versions').innerText()).includes('„Netto-EK“ statt „EK netto“'), 'and the profile has learned it as version 2');
  await send(page, list('april', { price: 'Netto-EK' }));
  check(await pill(page) === 'Ausgegeben', 'the next list with the new name asks nothing');
}

/** What is not like the last list waits. */
async function strange(browser, page) {
  const few = await send(page, list('mai', { price: 'Netto-EK', rows: 18 }));
  check(await pill(page) === 'Zu prüfen' && /18.*40/.test(await reasons(page)), 'a list with half of the articles waits, and says how many there were');
  check((await page.locator('.tf-put .mat-btn--primary').innerText()).includes('Trotzdem 18 Artikel ausgeben'), 'whoever has looked can put it out nevertheless');
  await tour(browser, [['delivery-odd', few]], await page.context().storageState());
  await speak(page, 'de');
  const slipped = await send(page, list('mai', { price: 'Netto-EK', slip: 7 }));
  check(await pill(page) === 'Zu prüfen' && /1 von 40 .*z\. B\. PF-2007: 592,80 statt 58,71/.test(await reasons(page)), 'a single price that is ten times too high waits, and the page names the article');
  await tour(browser, [['delivery-slip', slipped]], await page.context().storageState());
  await speak(page, 'de');
  await page.goto(HOME + '/import');
  await Promise.all([page.waitForURL(/\/deliveries/), page.setInputFiles(FIELD, [list('mai', { price: 'Netto-EK' }), list('juni', { price: 'Netto-EK' })])]);
  await page.waitForFunction(() => [...document.querySelectorAll('main tr')].some(row => /juni\.csv[^]*Zu prüfen/.test(row.innerText)));
  await press(page, 'main a:has-text("pellin_farben_juni.csv")');
  check(await pill(page) === 'Zu prüfen' && (await reasons(page)).includes('Kam zusammen mit „pellin_farben_mai.csv“. Welche ist neuer?'), 'of two lists that come together the second one waits for somebody to say which is newer');
  await tour(browser, [['delivery-together', at(page)]], await page.context().storageState());
  await speak(page, 'de');
  const dear = await send(page, list('juni', { price: 'Netto-EK', times: 100 }));
  check(await pill(page) === 'Zu prüfen' && (await reasons(page)).includes('Preis netto'), 'prices that are a hundred times as high wait');
  const other = await send(page, list('juli', { price: 'Netto-EK', from: 500 }));
  check(await pill(page) === 'Zu prüfen', 'the same columns with other articles wait');
  return [few, dear, other];
}

/** The page of a profile. */
async function profiles(browser, page, profile) {
  await page.goto(HOME + '/profiles');
  check((await page.locator('tr', { hasText: 'Pellin Farben' }).innerText()).includes('Zu prüfen'), 'the list of profiles says which supplier has something open');
  await page.goto(HOME + profile);
  check(await page.locator('.tf-flow > li').count() === 7 && (await page.locator('#open').innerText()).includes('pellin_farben_juli.csv'), 'the page of a profile shows its seven steps and what waits');
  await tour(browser, [['profiles', '/profiles'], ['profile', profile], ['profile-details', `${profile}/details`], ['profile-versions', `${profile}/versions`], ['profile-compare', `${profile}/versions/1`], ['import-supplier', `/import?profile=${profile.split('/').pop()}`]],
    await page.context().storageState());
  await speak(page, 'de');
  await page.goto(HOME + profile);
  await press(page, '.tf-flow button[value=output]');
  await calm(page);
  check(at(page).endsWith('/output'), 'each step leads to its station in the workbench');
  await answered(page, 'Outputs', () => page.click('#ask-true'));
  await calm(page);
  await Promise.all([page.waitForURL(/\/deliveries\/\d+$/), page.click('#save-only')]);
  await page.goto(HOME + profile);
  check((await page.locator('.tf-flow').innerText()).includes('Immer erst fragen'), 'a supplier can always be asked for');

  await page.goto(`${HOME}${profile}/versions/1`);
  check(/Preis netto\s+„EK netto“\s*[^]*„Netto-EK“/.test(await page.locator('.tf-compare').innerText()), 'two versions stand side by side');
  await confirm(page, '#restore', 'Fassung 1 zurückholen?', 'profile-restore-de-1440-light');
  check(await told(page, 'Fassung 1 ist zurück, als Fassung 4.'), 'restoring version 1 makes version 4');
  await page.waitForTimeout(1500);
}

/** The supplier is called something else, and so is what the files say. */
async function rename(browser, page, profile) {
  await page.goto(HOME + profile + '/details');
  check((await text(page)).includes('Ein neuer Name ändert auch: Lieferant.'), 'before a supplier is renamed the page says what changes with it');
  await tour(browser, [['profile-rename', at(page)]], await page.context().storageState());
  await speak(page, 'de');
  await page.goto(HOME + profile + '/details');
  await page.fill('[name=Name]', 'Pellin Farbwelt');
  await press(page, 'form.mat-form .mat-btn--primary');
  check((await page.locator('#versions').innerText()).includes('Lieferant: „Pellin Farbwelt“ statt „Pellin Farben“'), 'and the new name is in the next version');
  await page.goto(HOME + profile + '/details');
  await page.fill('[name=Name]', 'Pellin Farben');
  await press(page, 'form.mat-form .mat-btn--primary');
}

async function copies(page, profile) {
  await page.goto(HOME + profile);
  await press(page, '#copy');
  check(await page.inputValue('[name=Name]') === 'Pellin Farben (Kopie)', 'a copy asks for its name');
  await page.fill('[name=Name]', 'Pellin Lacke');
  await page.fill('[name=Description]', 'Kommt jeden Monat');
  await press(page, 'form.mat-form .mat-btn--primary');
  check((await text(page)).includes('Kopie von Pellin Farben') && (await text(page)).includes('Zum Ändern brauchst du eine Datei von diesem Lieferanten.'), 'the copy says where it comes from, and that it needs a list');
  await confirm(page, '#delete', '„Pellin Lacke“ löschen?');
  check(at(page) === '/profiles' && !(await text(page)).includes('Pellin Lacke'), 'and can be deleted');
}

/** Somebody who checks may answer for one file and not for ever. */
async function checker(browser, page) {
  await page.goto(HOME + '/settings/people/invite');
  await page.fill('[name=Name]', 'Carla Beispiel');
  await page.fill('[name=Email]', 'carla@example.com');
  await page.locator('label', { has: page.locator('[name=Role][value=Checker]') }).click();
  await press(page, 'form.mat-form .mat-btn--primary');
  const link = await page.locator('#once-link').innerText();
  const guest = await open(await browser.newContext({ ...SCREENS[1440], locale: LOCALES.de }));
  await fill(guest, link, { Password: 'Guest-4-Password' });
  const delivery = await send(guest, list('august', { price: 'Netto-EK' }));
  await guest.goto(`${HOME}${delivery}/question`);
  check(await guest.locator('[value=Always]').count() === 0 && await guest.locator('[name$=Forever]').count() === 0 && await guest.locator('[value=Once]').isChecked(), 'whoever only checks can answer for this file and not for ever');
  await tour(browser, [['question-checker', at(guest)]], await guest.context().storageState(), ['de']);
  await press(guest, 'form.mat-form .mat-btn--primary');
  await guest.waitForFunction(() => !document.querySelector('main .mat-pill--info'));
  check(await pill(guest) === 'Zu prüfen' && (await reasons(guest)).includes('haben sich seit der letzten Ausgabe geändert'), 'and the first list after somebody has changed the profile waits');
  await guest.context().close();
}

/** A list was taken for one of this supplier, has taught the profile a column, and somebody has saved another version on top. */
async function lesson(browser, page, profile) {
  const wrong = await send(page, list('august', { price: 'EK 2' }));
  await page.goto(`${HOME}${wrong}/question`);
  await press(page, 'form.mat-form .mat-btn--primary');
  await page.waitForFunction(() => !document.querySelector('main .mat-pill--info'));
  if (await pill(page) === 'Zu prüfen') await press(page, '.tf-put .mat-btn--primary');
  await page.waitForFunction(() => !document.querySelector('main .mat-pill--info'));
  check(await pill(page) === 'Ausgegeben', 'a list has gone out for the wrong supplier');
  await page.goto(HOME + profile + '/details');
  await page.fill('[name=Name]', 'Pellin Farbton');
  await press(page, 'form.mat-form .mat-btn--primary');
  await page.goto(HOME + wrong);
  await confirm(page, '.mat-btn-row .mat-btn--danger', 'löschen?');
  check((await page.locator('#left').innerText()).includes('Pellin Farbton liest weiter aus „EK 2“'), 'what it has taught stays under the newer version, and the page says so');
  await shoot(page, 'lesson-left-de-1440-light');
  await press(page, '#left a');
  check(at(page) === profile && await page.locator('#left').count() === 0, 'and leads to the profile');
}

async function remove(browser, page, profile, waiting) {
  await page.goto(HOME + profile);
  await page.click('#delete');
  await page.locator('.mat-dialog').waitFor();
  check(/offene Lieferungen brauchen dann ein anderes Profil/.test(await page.locator('.mat-dialog').innerText()), 'deleting says what becomes of the open lists');
  await Promise.all([page.waitForNavigation(), page.locator('.mat-dialog .mat-btn--danger').click()]);
  await page.goto(HOME + waiting);
  check(await pill(page) === 'Profil wählen', 'and they wait for another profile');
}

async function known(browser, page) {
  await speak(page, 'de');
  const profile = await first(page);
  await second(browser, page);
  await question(browser, page, profile);
  const [few] = await strange(browser, page);
  await profiles(browser, page, profile);
  await checker(browser, page);
  await rename(browser, page, profile);
  await copies(page, profile);
  await lesson(browser, page, profile);
  await remove(browser, page, profile, few);
}

module.exports = { known };
