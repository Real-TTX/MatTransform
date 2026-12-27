// The workbench: a new price list goes from the upload to 22 filled fields without an error, once with the mouse, once with the keyboard alone, and on a phone. Nothing gets lost on the way.
'use strict';
const { HOME, SCREENS, LOCALES, check, open, at, press, text, focused, confirm, shoot, pick, speak, tour, answered, move, add, lookAt } = require('./hands.js');

const { lost } = require('./lost.js');

const FIELD = '.tf-drop input[type=file]';
const TIERS = [['tier2_qty', 'Menge A'], ['tier2_price', 'Preis A'], ['tier3_qty', 'Menge B'], ['tier3_price', 'Preis B']];

/** A list the way suppliers write them: titles on top, currency signs, a word where a price should be, blanks at the ends, prices for larger quantities. */
function list(name, rows = 60) {
  const price = value => `${value.toLocaleString('de-DE', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} €`;
  const lines = [
    'Lindvogel GmbH;Preisliste 2027', 'Alle Preise ohne Steuer', '',
    'Artikel-Nr.;Bezeichnung;Beschreibung;Hersteller;Hersteller-Nr.;EAN;Warengruppe;VPE;Einheit;Händlerpreis;Währung;MwSt.;UVP;Bestand;Lieferzeit;Gewicht;gültig ab;Menge A;Preis A;Menge B;Preis B',
  ];
  for (let row = 1; row <= rows; row++) {
    const net = row * 31.7;
    lines.push([`LV-${1000 + row}`, row % 9 ? `Leuchte ${row}` : ` Leuchte  ${row} `, `Lampe Nummer ${row}`, 'Lindvogel', `M${row}`, '', row % 2 ? 'Innen' : 'Außen', 1, 'Stk.', row % 20 === 7 ? 'auf Anfrage' : price(net), 'EUR', '19 %',
      price(net * 1.9), row % 4 ? 'ja' : 'nein', row % 6, `${row % 5},250 kg`, '01.02.2027', 10, price(net * 0.95), 50, price(net * 0.9)].join(';'));
  }
  return { name, mimeType: 'text/csv', buffer: Buffer.from(lines.join('\r\n')) };
}

/** Waits until nothing is on its way and all rows are counted. */
const calm = page => page.waitForFunction(() => !document.body.classList.contains('is-busy') && !document.querySelector('[data-counting]:not([data-counting=""])'));
const go = async (page, selector) => { await page.click(selector); await calm(page); };
const chain = page => page.locator('.tf-chain').innerText();
const field = page => page.locator('.tf-fieldname').innerText();
const filled = page => page.locator('.tf-pane--list .tf-pane__head').innerText();
const station = page => page.locator('.tf-station').nth(2).innerText();
const numbers = page => page.locator('.tf-grid--rows tbody th').allInnerTexts();
const closed = page => page.waitForFunction(() => !document.querySelector('#step-dialog[open]'));

/** Brings a list; its page of the supplier opens by itself. */
async function bring(page, file) {
  await page.goto(HOME + '/import');
  await Promise.all([page.waitForURL(/\/import\/\d+$/), page.setInputFiles(FIELD, file)]);
}

/** Sends a list of a supplier who is known, and waits until MatTransform has done with it what it does by itself. */
async function send(page, file) {
  await page.goto(HOME + '/import');
  await Promise.all([page.waitForURL(/\/deliveries\/\d+/), page.setInputFiles(FIELD, file)]);
  await page.waitForFunction(() => document.querySelector('main .tf-title') && !document.querySelector('main .tf-title .mat-pill--info'));
  return at(page);
}

async function begin(page) {
  await bring(page, list('lindvogel_preisliste_2027.csv'));
  check(await page.inputValue('[name=Name]') === 'Lindvogel' && await focused(page) === 'Name', 'the supplier is proposed after the name of the file');
  const choose = at(page);
  await press(page, 'form.mat-form .mat-btn--primary');
  await calm(page);
  check(/^\/workbench\/\d+\/fields/.test(at(page)) && (await filled(page)).includes('18 von 27'), 'the workbench opens, and most columns have found their field');
  check((await station(page)).includes('mit Fehler') && await page.locator('.tf-fieldline.is-here.is-error').count() === 1, 'it begins with the first field that needs somebody');
  return choose;
}

/** The mouse does it: columns are chosen, an error is solved, a fixed value is set. */
async function mouse(page) {
  for (const [key, column] of TIERS) {
    await go(page, `#field-${key}`);
    await go(page, `.tf-free button[value="${column}"]`);
  }
  check((await filled(page)).includes('22 von 27') && (await page.locator('#field-tier3_price').innerText()).includes('Preis B'), 'a click on a free column fills a field');

  await go(page, '#field-price_net');
  check((await text(page)).includes('Preis netto: 3-mal keine Zahl, z. B. „auf Anfrage“') && await page.locator('.tf-grid--rows tbody tr').first().getAttribute('class').then(names => names.includes('is-bad')), 'an error says how many rows it holds back, and they stand on top');
  await go(page, '.tf-chip.is-bad');
  check(await page.locator('.tf-grid--rows tbody tr').count() === 3 && page.url().includes('shape='), 'a spelling shows only its rows, and stands in the address');
  await page.goBack();
  await calm(page);
  check(await page.locator('.tf-grid--rows tbody tr').count() > 10 && !page.url().includes('shape='), 'the way back works');
  const before = await numbers(page);
  const answers = await page.locator('[name=advice]:visible').allInnerTexts();
  check(answers.join('|') === 'Zeilen weglassen|Leeren, wenn „auf Anfrage“', `an error has two buttons that solve it: ${answers.join('|')}`);
  await answered(page, 'Advise', () => page.locator('[name=advice]:visible', { hasText: 'Leeren' }).click());
  await calm(page);
  check(!(await text(page)).includes('keine Zahl') && (await numbers(page)).join() === before.join(), 'a step solves it, and no row jumps away');
  check(/Leeren, wenn „auf Anfrage“[^]*Erste Zahl/.test(await chain(page)) && await focused(page) === 'step-0', 'the step stands where it works, and has the cursor');

  await go(page, '#field-supplier');
  check((await chain(page)).includes('Lindvogel') && (await filled(page)).includes('22 von 27') && !(await station(page)).includes('Fehler'), 'the supplier is filled in already: 22 of 27 fields, and none has an error');
  check((await page.locator('.tf-end').innerText()).includes('Kein Feld hat einen Fehler.'), 'and the end of the way says so');
}

/** Whoever is quick, or presses twice, gets what was meant. */
async function quick(page) {
  await go(page, '#field-price_net');
  await add(page, 'RoundTo', { Places: '2' });
  await closed(page);
  await calm(page);
  const steps = await page.locator('.tf-chain [data-item-key]').count();
  await answered(page, 'Open', () => page.click(`#step-${steps - 1}`));
  await page.dblclick('#step-dialog .mat-btn--danger');
  await closed(page);
  await calm(page);
  check(await page.locator('.tf-chain [data-item-key]').count() === steps - 1, 'pressing Remove twice removes one step');
  await answered(page, 'Sort', () => move(page, '#move-0', 'ArrowDown'));
  await calm(page);
  check(/Erste Zahl[^]*Leeren, wenn/.test(await chain(page)) && (await text(page)).includes('keine Zahl, z. B.'), 'steps change their place with the keyboard, and the error comes back');
  await answered(page, 'Sort', () => move(page, '#move-1', 'ArrowUp'));
  await calm(page);
}

/** Two windows on one profile: the later one is told, and nothing is overwritten. */
async function together(page) {
  const other = await open(page.context());
  await other.goto(page.url());
  await calm(other);
  await add(page, 'RoundTo', { Places: '1' });
  await closed(page);
  await answered(other, 'Switch', () => other.click('#switch-0'));
  check((await text(other)).includes('an anderer Stelle geändert') && (await chain(other)).includes('Auf 1 Stelle'), 'of two people the later one is told, and sees what the other one has done');
  await answered(other, 'Switch', () => other.click('#switch-2'));
  await calm(other);
  check((await text(other)).includes('Ausgeschaltet') && !(await text(other)).includes('an anderer Stelle'), 'and goes on from there');
  await other.close();
  await page.reload();
  await calm(page);
  check((await chain(page)).includes('Ausgeschaltet') && (await filled(page)).includes('22 von 27'), 'loading the page again loses nothing');
  await answered(page, 'Open', () => page.click('#step-2'));
  await answered(page, 'Remove', () => page.click('#step-dialog .mat-btn--danger'));
  await calm(page);
}

async function reading(page) {
  await go(page, '#station-0');
  check((await text(page)).includes('Erkannt') && await page.locator('.tf-raw .is-header th').innerText() === '4', 'the reading shows the file as it is, with the header that was found');
  await answered(page, 'Header', () => page.click('#header-3'));
  await calm(page);
  check((await text(page)).includes('Geändert'), 'another row is the header after a click on its number');
  await answered(page, 'Reset', () => page.click('[formaction$="handler=Reset"], form[action$="handler=Reset"] button'));
  await calm(page);
  check((await text(page)).includes('Erkannt') && (await filledStation(page)), 'and one click takes everything back');
  await page.evaluate(() => { for (const [name, value] of [['File.Numbers', 'English'], ['File.Dates', 'DayFirst']]) { const field = document.querySelector(`[name="${name}"]`); field.value = value; field.dispatchEvent(new Event('change', { bubbles: true })); } });
  await calm(page);
  check(await page.inputValue('[name="File.Numbers"]') === 'English' && await page.inputValue('[name="File.Dates"]') === 'DayFirst' && !(await text(page)).includes('an anderer Stelle'), 'two quick changes both count');
  await pick(page, 'File.Kind', 'JSON');
  await calm(page);
  check((await page.locator('main .mat-alert--danger').innerText()).includes('Wähle eine andere Dateiart.') && await page.locator('.tf-raw tbody tr').count() > 3, 'a kind that does not fit says so, and the file is still to be seen');
  await shoot(page, 'workbench-unreadable-de-1440-light', false);
  await answered(page, 'Reset', () => page.click('[formaction$="handler=Reset"], form[action$="handler=Reset"] button'));
  await calm(page);
  await go(page, '#station-2');
}

const filledStation = async page => !(await station(page)).includes('Fehler');

/** A step for all fields at once. */
async function shared(page) {
  await go(page, '#field-all');
  await answered(page, 'Catalog', () => page.click('#step-new'));
  await answered(page, 'Choose', () => page.click('#step-dialog [value=TidySpaces]'));
  await calm(page);
  check(/Bezeichnung[^]*6 Zeilen/.test(await page.locator('.tf-grid--cards').innerText()), 'a step for all fields says what it changes, field by field');
  await go(page, '#field-name');
  await answered(page, 'Here', () => page.click('.tf-chain__shared button'));
  await calm(page);
  check((await chain(page)).includes('Hier aus'), 'and a single field can do without it');
  await answered(page, 'Here', () => page.click('.tf-chain__shared button'));
  await calm(page);
}

/** Goes on with the tab key until the cursor stands there. */
async function reach(page, selector, key = 'Tab') {
  for (let i = 0; i < 90; i++) {
    if (await page.evaluate(wanted => document.activeElement.matches(wanted), selector)) return true;
    await page.keyboard.press(key);
  }
  check(false, `the keyboard gets to ${selector}`);
  return false;
}

/** The same once more without touching the mouse. */
async function keyboard(page) {
  await bring(page, list('lindvogel_nachtrag.csv'));
  await page.keyboard.press('Control+A');
  await page.keyboard.type('Lindvogel Nachtrag');
  await Promise.all([page.waitForURL(/\/workbench\//), page.keyboard.press('Enter')]);
  await calm(page);
  const enter = async handler => { await answered(page, handler, () => page.keyboard.press('Enter')); await calm(page); };
  const follow = async () => { await page.keyboard.press('Enter'); await page.waitForTimeout(30); await calm(page); };
  check((await field(page)).startsWith('Preis netto'), 'the first field with an error is open already');
  await reach(page, '#step-new');
  await enter('Catalog');
  await reach(page, '#step-dialog [value=EmptyWhen]');
  await enter('Choose');
  check(await focused(page) === 'Text', 'the cursor stands in the field of the step');
  await answered(page, 'Try', () => page.keyboard.type('auf Anfrage'));
  await enter('Put');
  await closed(page);
  check(await focused(page) === 'step-0', 'and at the new step afterwards');
  for (const [key, column] of TIERS) {
    await reach(page, '.tf-fieldline');
    await reach(page, `#field-${key}`, 'ArrowDown');
    await follow();
    await reach(page, `.tf-free button[value="${column}"]`);
    await enter('Column');
  }
  await reach(page, '#next');
  await follow();
  check(/\/result$/.test(at(page)), 'without an error left the main button leads to the result');
  await reach(page, '#next');
  await follow();
  check(/\/output$/.test(at(page)) && (await page.locator('.tf-out').innerText()).startsWith('3 Artikel ohne Preis netto'), 'and from there to the files, where the articles without a price are named');
  for (let i = 0; i < 2; i++) { await page.goBack(); await calm(page); }
  check((await filled(page)).includes('22 von 27') && !(await station(page)).includes('Fehler'), 'the keyboard alone fills 22 fields too');
  await reach(page, '#station-4');
  await follow();
  await reach(page, '#next');
  await Promise.all([page.waitForURL(/\/deliveries\/\d+$/), page.keyboard.press('Enter')]);
  await page.locator('.tf-files').waitFor();
  check(await page.locator('.tf-files a').count() === 3, 'and saves the profile and exports its files');
}

/** On a phone every step can be added and changed. */
async function phone(browser, state, address) {
  const context = await browser.newContext({ ...SCREENS[390], locale: LOCALES.de, storageState: state, reducedMotion: 'reduce' });
  const page = await open(context);
  await page.goto(`${HOME}${address}/fields/price_net`);
  await calm(page);
  const offers = async () => { await answered(page, 'Catalog', () => page.click('#step-new')); return page.locator('#step-dialog .tf-offer').evaluateAll(all => all.map(one => one.value)); };
  const all = await offers();
  await shoot(page, 'workbench-catalog-de-390-light', false);
  await page.click('#step-dialog [data-dialog-close]');
  await closed(page);
  const count = () => page.locator('.tf-chain [data-item-key]').count();
  const values = { Text: '1', By: '2', Count: '1', Places: '2', Minimum: '0', From: 'a', To: 'b' };
  const left = [];
  for (const offer of all.filter(one => one !== 'FixedValue')) {
    const before = await count();
    await offers();
    await answered(page, 'Choose', () => page.click(`#step-dialog [value="${offer}"]`));
    await page.waitForTimeout(50);
    if (await page.locator('#step-dialog[open]').count()) {
      for (const [name, value] of Object.entries(values)) if (await page.locator(`#step-dialog input[name="${name}"]:visible`).count()) await page.locator(`#step-dialog input[name="${name}"]`).first().fill(value);
      for (const name of ['Column', 'Rule']) if (await page.locator(`#step-dialog [name="${name}"]`).count()) { await page.locator('#step-dialog .mat-picker__trigger').first().click(); await page.locator('[role=option]:visible').last().click(); }
      await answered(page, 'Put', () => page.click('#step-dialog .mat-btn--primary'));
    }
    await calm(page);
    if (await count() !== before + 1) { left.push(offer); continue; }
    const place = await page.evaluate(() => document.activeElement.id);
    await answered(page, 'Open', () => page.click(`#${place}`));
    if (await page.locator('#step-dialog .mat-btn--primary').count()) await answered(page, 'Put', () => page.click('#step-dialog .mat-btn--primary'));
    else await page.click('#step-dialog [data-dialog-close]'); // there is nothing to set
    await closed(page);
    await calm(page);
    await answered(page, 'Open', () => page.click(`#${place}`));
    await answered(page, 'Remove', () => page.click('#step-dialog .mat-btn--danger'));
    await closed(page);
    await calm(page);
    if (await count() !== before) left.push(`${offer} stays`);
  }
  check(all.length > 15 && left.length === 0, `on a phone each of the ${all.length} steps can be added, changed and removed ${left.join(', ')}`);
  await add(page, 'FixedValue', { Text: '12,5' });
  await closed(page);
  await calm(page);
  check(await count() === 1 && (await text(page)).includes('Keine Spalte') && (await chain(page)).includes('12,50'), 'a fixed value takes the place of the column and its steps');
  await page.selectOption('#field-select', { label: 'Marke' });
  await calm(page);
  check(await field(page) === 'Marke', 'and the fields are in a select');
  await context.close();
}

/** Deletes a profile that has put something out. Otherwise the next lists with the same columns are taken for lists of that supplier. */
async function forget(page, supplier) {
  await page.goto(HOME + '/profiles');
  await press(page, `tr:has-text("${supplier}") a`);
  await confirm(page, '#delete', `„${supplier}“ löschen?`);
  check(at(page) === '/profiles' && await page.locator('tr', { hasText: supplier }).count() === 0, 'a profile can be deleted');
}

async function workbench(browser, page) {
  const choose = await begin(page);
  await mouse(page);
  const first = at(page).replace(/\/fields.*/, '');
  await quick(page);
  await together(page);
  await lost(page);
  await reading(page);
  await shared(page);
  await answered(page, 'Catalog', async () => { await go(page, '#field-price_net'); await page.click('#step-new'); });
  await lookAt(page, 'workbench-catalog');
  await answered(page, 'Choose', () => page.click('#step-dialog [value=WhenEmptyColumn]'));
  await lookAt(page, 'workbench-step');
  await page.click('#step-dialog [data-dialog-close]');
  check(at(page).startsWith(first) && !at(page).startsWith(choose), 'the address is that of the field');
  await keyboard(page);
  const state = await page.context().storageState();
  await phone(browser, state, first);
  await forget(page, 'Lindvogel Nachtrag');
  await bring(page, list('pellin_neu.csv', 25));
  const next = at(page);
  await bring(page, list('tannhof_neu.csv', 25));
  const delivery = at(page).replace('import', 'deliveries');
  await press(page, 'form:has([name=Name]) button[type=submit]'); // a new profile, although another one fits
  await calm(page);
  const fresh = at(page).replace(/\/fields.*/, '');
  await tour(browser, [['choose', next], ['workbench', `${fresh}/fields/price_net`], ['workbench-free', `${fresh}/fields/tier2_qty`], ['workbench-all', `${first}/fields/all`], ['workbench-none', `${fresh}/fields/all`],
    ['workbench-reading', `${fresh}/reading`], ['delivery-drafting', delivery]], state);
  await speak(page, 'de');
}

module.exports = { workbench, begin, keyboard, list, bring, send, calm, go, closed, forget };
