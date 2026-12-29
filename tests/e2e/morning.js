// A morning with this app: three lists have gone out by themselves, three wait for somebody. What was there before is deleted first, so this is also the picture in the README.
'use strict';
const { HOME, check, press, text, confirm, speak, tour, lookAt, pick, at } = require('./hands.js');
const { bring, send, calm, go } = require('./workbench.js');

const SUPPLIERS = {
  Falkner: { headings: 'Artikel-Nr.;Bezeichnung;Hersteller;Händlerpreis;VPE;Währung;MwSt.;Warengruppe', file: 'Falkner_Preisliste', sign: 'FK', article: 'Ordner', base: 4 },
  Pellin: { headings: 'Bestellnummer;Bezeichnung;Marke;EK netto;VPE;Währung;MwSt.;Farbton', file: 'pellin_farben', sign: 'PF', article: 'Wandfarbe', base: 21 },
  Tannhof: { headings: 'Artikelnummer;Artikelbezeichnung;Marke;Nettopreis;VPE;Währung;MwSt.;Werkstoff', file: 'tannhof-werkzeuge', sign: 'TH', article: 'Hammer', base: 12 },
  Lindvogel: { headings: 'Artikel;Name;Hersteller;Preis netto;VPE;Währung;MwSt.;Leuchtmittel', file: 'Lindvogel Leuchten', sign: 'LV', article: 'Leuchte', base: 39 },
};

/** The list of a month. In row `slip` the comma stands in the wrong place, and `price` is what its column is called this time. */
function list(supplier, month, { rows = 120, slip = 0, price } = {}) {
  const { headings, file, sign, article, base } = SUPPLIERS[supplier];
  const names = headings.split(';');
  if (price) names[3] = price;
  const lines = [names.join(';')];
  for (let row = 1; row <= rows; row++) {
    const net = ((base + row * 0.7) * (1 + month / 200) * (row === slip ? 10 : 1)).toFixed(2).replace('.', ',');
    lines.push([`${sign}-${1000 + row}`, `${article} ${row}`, supplier, net, row % 5 + 1, 'EUR', '19 %', row % 2 ? 'A' : 'B'].join(';'));
  }
  return { name: `${file}_2027-${String(month).padStart(2, '0')}.csv`, mimeType: 'text/csv', buffer: Buffer.from('\uFEFF' + lines.join('\r\n')) };
}

/** Deletes everything a list of the app shows, one after the other. */
async function clear(page, address, link, button) {
  for (let i = 0; i < 80; i++) {
    await page.goto(HOME + address);
    if (await page.locator(link).count() === 0) return;
    await press(page, link);
    await confirm(page, button, 'löschen?');
  }
}

/** The first list of a supplier makes the profile and goes out at a click. */
async function first(page, supplier, rows) {
  await bring(page, list(supplier, 1, { rows }));
  await page.fill('[name=Name]', supplier);
  await press(page, '#create');
  await calm(page);
  await go(page, '#station-4');
  await Promise.all([page.waitForURL(/\/deliveries\/\d+$/), page.click('#next')]);
  await page.waitForFunction(() => !document.querySelector('main .mat-pill--info'));
  return at(page);
}

/** Whoever lets old deliveries go is asked how many that would be. */
async function keep(page) {
  await first(page, 'Tannhof');
  for (let month = 2; month <= 12; month++) await send(page, list('Tannhof', month));
  await page.goto(HOME + '/settings/backup');
  await pick(page, 'Keep', 'Die letzten 10'); // the first of the choices
  await press(page, '#keep button[type=submit]');
  check((await page.locator('#keep').innerText()).includes('2 Lieferungen löschen?'), 'before old deliveries are deleted the page asks, and says how many');
  await lookAt(page, 'backup-keep-question', true);
  await press(page, '#keep a');
  check(await page.locator('[name=Keep]').inputValue() !== '10', 'and whoever says no changes nothing');
}

/** The prices of this list say their currency and no column does, and the file it goes into is used by all suppliers. */
async function offers(browser, page) {
  await bring(page, { name: 'Falkner Farben.csv', mimeType: 'text/csv', buffer: Buffer.from('\uFEFFNr.;Artikelname;Einkaufspreis\r\n' + [1, 2, 3, 4, 5, 6].map(row => `FF-${row};Farbe ${row};${row + 3},50 €`).join('\r\n')) });
  await page.fill('[name=Name]', 'Falkner Farben');
  await press(page, '#create');
  await calm(page);
  await go(page, '#station-2');
  await go(page, '#field-currency');
  await tour(browser, [['workbench-currency', at(page)]], await page.context().storageState());
  await speak(page, 'de');
  await page.goto(HOME + '/targets/1/outputs/1');
  await press(page, '.mat-btn--danger');
  check((await page.locator('#used').innerText()).includes('Falkner'), 'an output in use is not deleted, and the page says who uses it');
  await lookAt(page, 'output-used', true);
}

/** `page` is that of the administrator. */
async function morning(browser, page) {
  await speak(page, 'de');
  await keep(page);
  await clear(page, '/profiles', '.mat-table__name a, td.mat-table__primary a', '#delete');
  await clear(page, '/deliveries', '.tf-deliveries td a[href^="/deliveries/"]', '.mat-btn-row .mat-btn--danger');
  for (const [supplier, rows] of [['Tannhof', 86], ['Pellin', 214], ['Falkner', 142]]) {
    const old = await first(page, supplier, rows);
    await send(page, list(supplier, 2, { rows }));
    await page.goto(HOME + old);
    await confirm(page, '.mat-btn-row .mat-btn--danger', 'löschen?');
  }
  const slip = await send(page, list('Falkner', 3, { rows: 142, slip: 17 }));
  await send(page, list('Pellin', 3, { rows: 214, price: 'Netto-EK' }));
  await bring(page, list('Lindvogel', 3));
  await page.goto(HOME + '/');
  check((await page.locator('.mat-badge--warn').innerText()) === '3' && await page.locator('#written li').count() === 3 && (await text(page)).split('von selbst').length === 4, 'three lists wait, and three have gone out by themselves');
  await tour(browser, [['morning', '/'], ['morning-deliveries', '/deliveries'], ['morning-slip', slip]], await page.context().storageState());
  await offers(browser, page);
}

module.exports = { morning };
