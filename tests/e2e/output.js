// What the whole app is for: a profile is saved, its files go out and are what the list says. The next list of the supplier goes the same way, and two people with one profile lose nothing.
'use strict';
const fs = require('fs');
const { HOME, check, SCREENS, LOCALES, open, at, press, fill, text, told, confirm, shoot, speak, tour, answered, add } = require('./hands.js');
const { list, bring, calm, go, closed } = require('./workbench.js');

const DELIVERY = /\/deliveries\/\d+$/;

/** Waits until nothing is being calculated any more. */
const done = page => page.waitForFunction(() => !document.querySelector('main .mat-pill--info'));
const hints = page => page.locator('.tf-hints').innerText();

/** Downloads a file from the page of a delivery. */
async function fetchFile(page, name) {
  const [download] = await Promise.all([page.waitForEvent('download'), page.click(`.tf-files a[download$="${name}"]`)]);
  return { name: download.suggestedFilename(), text: fs.readFileSync(await download.path(), 'utf8') };
}

/** Somebody else who works with the profiles. */
async function colleague(browser, page) {
  await page.goto(HOME + '/settings/people/invite');
  await page.fill('[name=Name]', 'Hanna Beispiel');
  await page.fill('[name=Email]', 'hanna@example.com');
  await page.locator('label', { has: page.locator('[name=Role][value=Editor]') }).click();
  await press(page, 'form.mat-form .mat-btn--primary');
  const link = await page.locator('#once-link').innerText();
  const guest = await open(await browser.newContext({ ...SCREENS[1440], locale: LOCALES.de }));
  await fill(guest, link, { Password: 'Guest-3-Password' });
  return guest;
}

/** A new supplier, and three files on the computer. */
async function first(page) {
  await bring(page, list('falkner_preisliste_2027.csv'));
  await press(page, 'form:has([name=Name]) button[type=submit]'); // a new profile, although another one fits
  await calm(page);
  await add(page, 'EmptyWhen', { Text: 'auf Anfrage' });
  await closed(page);
  await calm(page);
  await go(page, '#station-2');
  check((await text(page)).includes('Keine Hinweise') && (await page.locator('.tf-big').innerText()).startsWith('60'), 'the last station says how many articles are ready, and that nothing is wrong');
  check(/LV-1001[^]*31,70/.test(await page.locator('.tf-out__table').innerText()), 'and shows how they arrive in the first file');
  const outputs = page.locator('.tf-outputs input');
  for (let i = 0; i < 3; i++) await answered(page, 'Outputs', () => outputs.nth(i).click());
  await calm(page);
  check((await page.locator('.tf-end.is-error').innerText()).includes('keine Ausgabe') && await page.locator('#next').isDisabled(), 'without a file nothing can go out, and the reason stands at the button');
  for (let i = 0; i < 3; i++) await answered(page, 'Outputs', () => outputs.nth(i).click());
  await calm(page);
  check((await page.locator('#next').innerText()).includes('Speichern und 60 ausgeben'), 'the button says what it does');
  await Promise.all([page.waitForURL(DELIVERY), page.locator('#next').dblclick()]);
  check(await told(page, 'Gespeichert als Fassung 1.'), 'saving and putting out are one click');
  await done(page);
  check((await page.locator('h1').innerText()) === 'Falkner' && (await text(page)).includes('Profil, Fassung 1') && await page.locator('.tf-files a').count() === 3, 'and three files are there');

  const csv = await fetchFile(page, '.csv');
  const lines = csv.text.split('\r\n');
  check(csv.text.startsWith('sku;name;brand;gtin;pack_size;price_net;available;valid_from\r\n') && lines.length === 62 && lines[1] === 'LV-1001;Leuchte 1;Lindvogel;;1;31,70;1;2027-02-01', 'the table has a line for each article, with commas for Excel');
  const json = JSON.parse((await fetchFile(page, '.json')).text);
  check(json.length === 60 && json[0].sku === 'LV-1001' && json[0].price_net === 31.7 && json[0].tax_rate === 19, 'the JSON file has numbers');
  const xml = (await fetchFile(page, '.xml')).text;
  check(xml.split('<sku>').length === 61 && xml.includes('<price_net>31.70</price_net>') && xml.includes('<category>Außen</category>'), 'and the XML file all fields');
  return at(page);
}

/** A list like the first one, with a formula as a name and a price that is none. */
function next() {
  const { name, mimeType, buffer } = list('falkner_preisliste_2028.csv');
  return { name, mimeType, buffer: Buffer.from(buffer.toString().replace('Leuchte 3;', '=1+1;').replace('Lampe Nummer 3;', '-Lampe;').replace(';158,50 €;', ';nach Vereinbarung;')) };
}

/** The next list of the supplier: its profile is found, and what has an error stays out and is told. */
async function second(page) {
  await bring(page, next());
  const choose = at(page);
  check((await text(page)).includes('21 von 21 Spalten passen.') && await page.locator('.mat-picker__trigger').first().innerText().then(words => words.includes('Falkner')), 'the profile whose columns fit is chosen already');
  await press(page, '[action$="handler=Profile"] button[type=submit]');
  await done(page);
  check((await text(page)).includes('Zu prüfen') && /1 Zeile: keine Zahl, z. B. „nach Vereinbarung“[^]*Preis netto\. Die Zeile bleibt draußen\./.test(await hints(page)), 'the page says which row stays out and why');
  const delivery = at(page);
  await press(page, '.tf-put a');
  check((await text(page)).includes('=1+1') && (await page.locator('main').innerText()).includes('Die ersten 50 von 59 Artikeln.'), 'the result can be looked at before anything goes out');
  await shoot(page, 'result-look-de-1440-light');
  await page.goto(HOME + delivery);
  await press(page, '.tf-put .mat-btn--primary');
  await done(page);
  const csv = await fetchFile(page, '.csv');
  check(csv.text.includes("LV-1003;'=1+1;Lindvogel") && !csv.text.includes('LV-1005') && (await text(page)).includes('1 Zelle mit einer Formel entschärft'), 'a formula arrives harmless, and the page says so');
  const back = await fetchFile(page, 'held-back.csv');
  check(back.text.startsWith('\uFEFFZeile;Grund;Artikel-Nr.') && back.text.split('\r\n').length === 3 && /\r\n9;Preis netto: „nach Vereinbarung“ ist keine Zahl;LV-1005;/.test(back.text), 'the row that stays out has a file of its own, with the reason and what the list said');
  return { choose, delivery };
}

/** The profile is opened again, changed, thrown away and saved. Somebody else has saved first. */
async function change(browser, page, delivery) {
  await page.goto(HOME + delivery);
  await press(page, '[formaction$="handler=Open"]');
  await calm(page);
  const bench = at(page).replace(/\/fields.*/, '');
  check(await page.locator('.tf-savebar').count() === 0, 'a profile that is opened again has nothing to save');
  await go(page, '#field-name');
  await add(page, 'PutInFront', { Text: 'Neu: ' });
  await closed(page);
  await calm(page);
  check((await page.locator('.tf-savebar').innerText()).includes('Als Fassung 2 speichern'), 'after a change the page says that it is not saved');
  await shoot(page, 'workbench-unsaved-de-1440-light', false);
  await confirm(page, '#discard', 'Änderungen verwerfen?', 'workbench-discard-de-1440-light');
  await calm(page);
  check(await page.locator('.tf-savebar').count() === 0 && !(await page.locator('.tf-chain').innerText()).includes('Neu:'), 'and a click takes it back');
  await add(page, 'PutInFront', { Text: 'LV ' });
  await closed(page);
  await calm(page);
  return bench;
}

/** Two people change one profile. The second one hears of it before anything is saved, and decides. */
async function together(browser, page, bench, delivery) {
  const guest = await colleague(browser, page);
  await page.goto(`${HOME}${bench}/fields/name`);
  await calm(page);
  await guest.goto(HOME + delivery);
  await press(guest, '[formaction$="handler=Open"]');
  await calm(guest);
  await go(guest, '#field-description');
  await add(guest, 'PutInFront', { Text: 'Info: ' });
  await closed(guest);
  await calm(guest);
  await Promise.all([guest.waitForURL(DELIVERY), guest.click('#save')]);
  check(await told(guest, 'Gespeichert als Fassung 2.'), 'somebody else opens the same profile, changes it and saves');
  await Promise.all([page.waitForNavigation(), page.click('#save')]);
  check((await text(page)).includes('Hanna Beispiel hat Fassung 2 gespeichert.') && await page.locator('#save').count() === 0, 'whoever saves after that hears of it, and nothing is overwritten');
  await tour(browser, [['workbench-overtaken', at(page)]], await page.context().storageState());
  await speak(page, 'de');
  await page.goto(`${HOME}${bench}/fields/name`);
  await calm(page);
  await Promise.all([page.waitForURL(DELIVERY), page.click('#save-over')]);
  check(await told(page, 'Gespeichert als Fassung 3.'), 'and saves it as the next version nevertheless');
  await guest.context().close();
}

/** A list without a column that the profile needs. */
async function without(browser, page) {
  const { name, mimeType, buffer } = next();
  await bring(page, { name: name.replace('2028', '2029'), mimeType, buffer: Buffer.from(buffer.toString().replace('Händlerpreis', 'EK')) });
  await press(page, '[action$="handler=Profile"] button[type=submit]');
  await done(page);
  check((await page.locator('.mat-alert--danger').innerText()).includes('Händlerpreis') && await page.locator('.tf-put button[type=submit]').count() === 0, 'when a column is missing nothing can go out, and the page says which one');
  await tour(browser, [['delivery-blocked', at(page)], ['home-waiting', '/'], ['deliveries-waiting', '/deliveries']], await page.context().storageState());
  await speak(page, 'de');
}

async function output(browser, page) {
  const old = await first(page);
  const { choose, delivery } = await second(page);
  const again = await change(browser, page, delivery);
  await bring(page, next());
  const open = at(page);
  await tour(browser, [['output-changed', `${again}/output`], ['workbench-savebar', `${again}/fields/name`], ['delivery-done', old], ['delivery-done-hints', delivery], ['result', `${delivery}/result`], ['choose-known', open]],
    await page.context().storageState());
  await speak(page, 'de');
  await together(browser, page, again, delivery);
  await done(page);
  check((await text(page)).includes('Zu prüfen') && (await text(page)).includes('Profil, Fassung 3') && await page.locator('.tf-files a').count() === 4, 'only saving puts nothing out: the result is new, and the files of before are still there');
  await tour(browser, [['delivery-check', delivery]], await page.context().storageState());
  await speak(page, 'de');
  await without(browser, page);
}

module.exports = { output };
