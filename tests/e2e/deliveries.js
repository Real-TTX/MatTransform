// The way of a price list: it is dropped or chosen, read in the background, looked at, found again, fetched and deleted.
'use strict';
const fs = require('fs');
const path = require('path');
const { HOME, SCREENS, LOCALES, check, open, at, press, text, told, confirm, shoot, speak, tour } = require('./hands.js');

const file = name => path.join(__dirname, 'files', name);
const FIELD = '.tf-drop input[type=file]';
const DELIVERY = /\/deliveries\/\d+$/;

/** Chooses files the way a person does; they go off by themselves. */
const choose = (page, files) => Promise.all([page.waitForNavigation(), page.setInputFiles(FIELD, files)]);
const read = page => page.waitForFunction(() => !document.querySelector('main .mat-pill--info')); // nothing is being read any more

/** One file that is a list leads on to the choice of its supplier. Its delivery is a link away. */
async function lead(page) {
  await page.waitForURL(/\/import\/\d+$/);
  await press(page, 'main .tf-file a');
}

/** Lets files fall somewhere on the page. */
async function drop(page, target, names) {
  const files = names.map(name => ({ name, bytes: fs.readFileSync(file(name)).toString('base64') }));
  await Promise.all([page.waitForNavigation(), page.evaluate(({ target, files }) => {
    const dataTransfer = new DataTransfer();
    for (const { name, bytes } of files) dataTransfer.items.add(new File([Uint8Array.from(atob(bytes), c => c.charCodeAt(0))], name));
    const place = document.querySelector(target);
    for (const type of ['dragenter', 'dragover', 'drop']) place.dispatchEvent(new DragEvent(type, { dataTransfer, bubbles: true, cancelable: true }));
  }, { target, files })]);
}

/** Files hang above the page and go away again. */
async function hover(page) {
  await page.goto(HOME + '/');
  const drag = (type, target) => page.evaluate(({ type, target }) => {
    const dataTransfer = new DataTransfer();
    dataTransfer.items.add(new File(['a;b'], 'a.csv'));
    document.querySelector(target).dispatchEvent(new DragEvent(type, { dataTransfer, bubbles: true, cancelable: true }));
  }, { type, target });
  await drag('dragover', 'h1');
  const veil = page.locator('.tf-veil');
  check(await veil.isVisible() && (await veil.innerText()).includes('Preisliste hier ablegen'), 'while a file hangs above the page, all of it says that it may fall');
  await shoot(page, 'start-drag-de-1440-light');
  await drag('dragleave', '.tf-veil');
  check(!await veil.isVisible(), 'and nothing of it stays when it goes away');
}

/** A list with more columns than anybody wants to see at once. */
function wide(columns) {
  const cells = word => Array.from({ length: columns }, (_, i) => `${word} ${i + 1}`).join(';');
  return { name: 'pellin-merkmale.csv', mimeType: 'text/csv', buffer: Buffer.from([cells('Merkmal'), cells('Wert'), cells('Wort')].join('\r\n')) };
}

/** Many rows, so that reading them takes long enough to be seen. */
function large(rows) {
  const lines = ['Artikelnummer;Bezeichnung;EK netto'];
  for (let row = 0; row < rows; row++) lines.push(`FA-${row};Wandfarbe Nummer ${row} mit einem recht langen Namen;${row % 90},50`);
  return { name: 'falkner-gesamt.csv', mimeType: 'text/csv', buffer: Buffer.from(lines.join('\r\n')) };
}

async function first(browser, page) {
  await hover(page);
  await page.goto(HOME + '/deliveries');
  check((await text(page)).includes('Noch keine Lieferung'), 'without a delivery the list says how to begin');
  await tour(browser, [['start-new', '/'], ['import', '/import'], ['deliveries-none', '/deliveries']], await page.context().storageState());
  await speak(page, 'de');
  await page.goto(HOME + '/');
  await drop(page, 'h1', ['tannhof-werkzeuge.xlsx']);
  await lead(page);
  check(DELIVERY.test(at(page)), 'a price list may fall anywhere on the start page, and it asks for the supplier');
  const words = await text(page);
  check(words.includes('Excel, Liste „Preise“, 36 Zeilen, 8 Spalten') && words.includes('Profil wählen'), 'the sheet with the prices is found');
  check(words.includes('Gelesen wird „Preise“, nicht '), 'and the page says that there are others');
  check(words.includes('Bezeichnung') && words.includes('TH-1001') && words.includes('36 Zeilen gelesen'), 'the columns show examples, and the history says what has happened');
}

async function refused(page) {
  await page.goto(HOME + '/import');
  await choose(page, file('lindvogel.pdf'));
  await read(page);
  check((await text(page)).includes('PDF kann MatTransform nicht lesen'), 'a file that is no list says what it is and what to do');
  await page.goto(HOME + '/import');
  await page.setInputFiles(FIELD, Array.from({ length: 11 }, (_, i) => ({ name: `${i}.csv`, mimeType: 'text/csv', buffer: Buffer.from('a;b') })));
  check(at(page) === '/import' && (await text(page)).includes('Das sind 11 Dateien. Wähle höchstens 10.'), 'too many files are refused before they travel');
  await shoot(page, 'import-too-many-de-1440-light');
}

async function several(page) {
  await page.goto(HOME + '/import');
  await choose(page, [file('falkner-farben.csv'), file('pellin-leuchten.json')]);
  check(at(page) === '/deliveries' && (await page.locator('#arrived').innerText()).includes('2 Dateien importiert.'), 'several files arrive at once');
  await read(page);
  check(await page.locator('tbody tr').count() === 4 && await page.locator('.mat-nav__badge').innerText().then(words => words.startsWith('3')), 'the list goes on by itself, and the menu counts what waits');
  await page.fill('[name=q]', 'pellin');
  await Promise.all([page.waitForNavigation(), page.press('[name=q]', 'Enter')]);
  check(await page.locator('tbody tr').count() === 1, 'a delivery is found by a part of its file name');
  await press(page, '.mat-table__name a');
  check((await text(page)).includes('JSON, Liste') || (await text(page)).includes('JSON, 3 Zeilen'), 'the list in a JSON file is found');
  check(/price \/ net[^]*39,5/.test(await text(page)), 'and values inside of a value have columns of their own');
}

/** Of many columns the first ones are enough at first. */
async function manyColumns(page) {
  await page.goto(HOME + '/import');
  await choose(page, wide(80));
  await lead(page);
  const rows = page.locator('.tf-found tbody tr');
  check(await rows.count() === 15, 'of a wide list the first columns are shown');
  await press(page, '.mat-card__foot a');
  check(await rows.count() === 80 && await page.locator('.tf-found').evaluate(el => el.scrollHeight > el.clientHeight), 'and all of them in a frame that scrolls');
  return at(page);
}

/** The page changes by itself, but not while somebody marks a text. */
async function slow(page) {
  await page.goto(HOME + '/import');
  await choose(page, large(600_000));
  check((await text(page)).includes('Datei wird gelesen …'), 'as long as a file is read, its page says so');
  await shoot(page, 'delivery-reading-de-1440-light');
  await page.setViewportSize(SCREENS[390].viewport);
  await page.waitForTimeout(300); // the menu goes aside
  await shoot(page, 'delivery-reading-de-390-light');
  await page.setViewportSize(SCREENS[1440].viewport);
  await page.waitForURL(/\/import\/\d+$/);
  check((await text(page)).includes('600.000 Zeilen'), 'and leads on to the supplier as soon as the rows are known');

  // a form that is refused has an address of its own, and the page goes on all the same
  await page.goto(HOME + '/import');
  await choose(page, large(300_000));
  await Promise.all([page.waitForNavigation(), page.evaluate(() => document.querySelector('main form').requestSubmit())]);
  check((await text(page)).includes('Die Datei wird gerade gelesen.'), 'a file that is being read is not deleted');
  await page.evaluate(() => { window.here = true; });
  await page.locator('.mat-pill', { hasText: 'Profil wählen' }).waitFor();
  check(await page.evaluate(() => window.here) && (await text(page)).includes('300.000 Zeilen'), 'and its page shows what was found without being loaded again');
  check(await page.locator('.mat-sr-only[role=status]').innerText().then(words => words.includes('300.000 Zeilen')), 'a screen reader is told as well');
}

/** The same file once more: it is named, fetched and deleted. */
async function again(page) {
  await page.goto(HOME + '/import');
  await choose(page, file('tannhof-werkzeuge.xlsx'));
  await lead(page);
  const twin = at(page);
  check((await text(page)).includes('Diese Datei kam schon heute'), 'the same file once more is noticed');
  const [download] = await Promise.all([page.waitForEvent('download'), page.click('a[href$="/original"]')]);
  check(download.suggestedFilename() === 'tannhof-werkzeuge.xlsx' && fs.readFileSync(await download.path()).equals(fs.readFileSync(file('tannhof-werkzeuge.xlsx'))), 'the original comes back as it was');
  await confirm(page, '.mat-btn-row .mat-btn--danger', '„tannhof-werkzeuge.xlsx“ löschen?', 'delivery-delete-de-1440-light');
  page.expectsErrors = true;
  check(await told(page, 'Lieferung gelöscht.') && (await page.goto(HOME + twin)).status() === 404, 'it is deleted after a question');
  page.expectsErrors = false;
}

/** What a phone shows of the drop zone is only its button. */
async function phone(browser, state) {
  const context = await browser.newContext({ ...SCREENS[390], locale: LOCALES.de, storageState: state });
  const page = await open(context);
  await page.goto(HOME + '/');
  check(await page.locator('.tf-drop .mat-btn').isVisible() && !await page.locator('.tf-drop__text').isVisible(), 'on a phone the button is enough');
  await choose(page, file('falkner-farben.csv'));
  await lead(page);
  check(DELIVERY.test(at(page)), 'and it sends the file');
  await page.goto(HOME + '/import');
  check((await text(page)).includes('Preisliste importieren') && !(await text(page)).includes('ablegen'), 'and nobody is asked to drop something');
  await context.close();
}

async function deliveries(browser, page) {
  await first(browser, page);
  const list = at(page);
  await refused(page);
  await several(page);
  await slow(page);
  const many = await manyColumns(page);
  await again(page);
  const state = await page.context().storageState();
  await phone(browser, state);
  await page.goto(HOME + '/deliveries?show=Unreadable');
  const broken = await page.locator('.mat-table__name a').getAttribute('href');
  await tour(browser, [['start', '/'], ['deliveries', '/deliveries'], ['deliveries-unreadable', '/deliveries?show=Unreadable'], ['deliveries-nothing', '/deliveries?q=nothing-like-this'], ['delivery', list], ['delivery-unreadable', broken], ['delivery-wide', many + '?all=true']], state);
  await speak(page, 'de');
}

module.exports = { deliveries };
