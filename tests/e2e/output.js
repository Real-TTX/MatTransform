// What the whole app is for: a profile is saved, its files go out and are what the list says. The next list of the supplier goes the same way, and two people with one profile lose nothing.
'use strict';
const fs = require('fs');
const path = require('path');
const { HOME, check, SCREENS, LOCALES, open, at, press, fill, text, told, confirm, shoot, speak, tour, answered, add, lookAt } = require('./hands.js');
const { list, bring, send, calm, go, closed } = require('./workbench.js');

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
  await go(page, '#station-4');
  check((await page.locator('.tf-big').innerText()).startsWith('60'), 'the last station says how many articles are ready');
  check((await text(page)).includes('3 Artikel ohne Preis netto') && !(await text(page)).includes('Keine Hinweise'), 'and that some of them have no price');
  check(/LV-1001[^]*31,70/.test(await page.locator('.tf-out__table').innerText()), 'and shows how they arrive in the first file');
  const outputs = page.locator('.tf-outputs input');
  for (let i = 0; i < 3; i++) await answered(page, 'Outputs', () => outputs.nth(i).click());
  await calm(page);
  check((await page.locator('.tf-end.is-error').innerText()).includes('Wähle eine Ausgabe.') && await page.locator('#next').isDisabled(), 'without a file nothing can go out, and the reason stands at the button');
  for (let i = 0; i < 3; i++) await answered(page, 'Outputs', () => outputs.nth(i).click());
  await calm(page);
  check((await page.locator('#next').innerText()).includes('Speichern und 60 ausgeben'), 'the button says what it does');
  await Promise.all([page.waitForURL(DELIVERY), page.locator('#next').dblclick()]);
  check(await told(page, 'Profil gespeichert (Fassung 1).'), 'saving and exporting are one click');
  await done(page);
  check((await page.locator('h1').innerText()) === 'Falkner' && (await text(page)).includes('Profil, Fassung 1') && await page.locator('.tf-files a').count() === 3, 'and three files are there');
  check((await text(page)).includes('60 Artikel ausgegeben') && await page.locator('main .mat-btn--primary').count() === 0, 'nothing on the page looks as if something were left to do');

  const [pack] = await Promise.all([page.waitForEvent('download'), page.click('#all')]);
  const entries = fs.readFileSync(await pack.path()).toString('latin1').match(/PK\x03\x04/g);
  check(pack.suggestedFilename() === 'falkner_preisliste_2027.zip' && entries.length === 3, 'all of them can be downloaded as one ZIP');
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

/** The same with half of the articles. */
function half() {
  const { name, mimeType, buffer } = next();
  return { name: name.replace('2028', '2028_Auszug'), mimeType, buffer: Buffer.from(buffer.toString().split('\r\n').slice(0, 28).join('\r\n')) };
}

/** The next list of the supplier: its profile is found, and it waits because of an error that the last list did not have. The row with the error stays out. */
async function second(page) {
  await send(page, next());
  check((await page.locator('#reasons').innerText()).includes('Preis netto') && (await page.locator('.mat-timeline').innerText()).includes('Als Falkner erkannt'), 'the next list is calculated with the profile of its supplier, and waits because it has an error that is new');
  check((await text(page)).includes('Zu prüfen') && /Preis netto: einmal keine Zahl, z. B. „nach Vereinbarung“\s+Die Zeile bleibt draußen\./.test(await hints(page)), 'the page says which row stays out and why');
  const delivery = at(page);
  await press(page, '#rows');
  check(/9\s+Preis netto: „nach Vereinbarung“ ist keine Zahl\s+Beheben\s+LV-1005/.test(await page.locator('.tf-held').innerText()), 'the row that stays out can be seen before anything goes out, as the list has it');
  await press(page, '.tf-held button');
  await calm(page);
  check(/\/fields\/price_net$/.test(at(page)) && page.url().endsWith('row=9'), 'and a click leads to the field that has to be changed');
  await page.goto(HOME + delivery);
  await press(page, '.tf-put .mat-btn--ghost');
  check((await text(page)).includes('=1+1') && (await page.locator('main').innerText()).includes('Die ersten 50 von 59 Artikeln.'), 'the result can be looked at before anything goes out');
  await shoot(page, 'result-look-de-1440-light');
  await page.goto(HOME + delivery);
  await press(page, '.tf-put .mat-btn--primary');
  await done(page);
  const csv = await fetchFile(page, '.csv');
  check(csv.text.includes("LV-1003;'=1+1;Lindvogel") && !csv.text.includes('LV-1005') && (await text(page)).includes('1 Formel als Text ausgegeben'), 'a formula arrives harmless, and the page says so');
  const back = await fetchFile(page, 'Zeilen mit Fehler.csv');
  check(/^Falkner \d{4}-\d\d-\d\d Zeilen mit Fehler\.csv$/.test(back.name), 'the file with the rows that stay out is called after the supplier and the day');
  check(back.text.startsWith('\uFEFFZeile;Grund;Artikel-Nr.') && back.text.split('\r\n').length === 3 && /\r\n9;Preis netto: „nach Vereinbarung“ ist keine Zahl;LV-1005;/.test(back.text), 'the row that stays out has a file of its own, with the reason and what the list said');
  return delivery;
}

/** One of the files is made once more. The others stay as they are. */
async function anew(page) {
  const old = await page.locator('.tf-files a').evaluateAll(all => all.map(one => one.getAttribute('href')));
  await page.click('.tf-again summary');
  await shoot(page, 'delivery-again-de-1440-light');
  for (const box of await page.locator('.tf-again input[type=checkbox]').all()) if ((await box.getAttribute('id')) !== 'output-webshop1') await box.uncheck();
  await press(page, '.tf-again button[type=submit]');
  await done(page);
  const now = await page.locator('.tf-files a').evaluateAll(all => all.map(one => one.getAttribute('href')));
  check(now.length === 4 && now[0] !== old[0] && now[1] === old[1] && now[2] === old[2], 'only the file that somebody wants anew is replaced');
  check(await page.locator('.tf-older').count() === 2, 'and the others say when they were written');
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
  check(await told(guest, 'Profil gespeichert (Fassung 2).'), 'somebody else opens the same profile, changes it and saves');
  await Promise.all([page.waitForNavigation(), page.click('#save')]);
  check((await text(page)).includes('Hanna Beispiel hat inzwischen Fassung 2 gespeichert') && await page.locator('#save').count() === 0, 'whoever saves after that hears of it, and nothing is overwritten');
  await press(page, '#compare');
  const beside = await page.locator('main').innerText();
  check(beside.includes('Fassung 2 (Hanna Beispiel)') && beside.includes('Deine Änderungen') && beside.includes('2 Unterschiede') && await page.locator('#restore').count() === 0, 'both sides stand beside each other, and nothing there undoes the other one');
  await tour(browser, [['workbench-overtaken', bench + '/fields/name'], ['workbench-compare', at(page)]], await page.context().storageState());
  await speak(page, 'de');
  await page.goto(`${HOME}${bench}/fields/name`);
  await calm(page);
  await Promise.all([page.waitForURL(DELIVERY), page.click('#save-over')]);
  check(await told(page, 'Profil gespeichert (Fassung 3).'), 'and saves it as the next version nevertheless');
  await guest.context().close();
}

/** The same supplier for another shop: a copy of its profile. */
async function twin(page, delivery) {
  await page.goto(HOME + delivery);
  await press(page, '.mat-page__sub a');
  await press(page, '#copy');
  await page.fill('[name=Name]', 'Falkner Zwei');
  await press(page, 'form.mat-form .mat-btn--primary');
  return at(page);
}

/** The wrong supplier was chosen. Another one is only taken when somebody has chosen it. */
async function wrong(page, choose, copy) {
  const delivery = choose.replace('import', 'deliveries');
  await page.goto(HOME + choose);
  check((await text(page)).includes('17 von 17 Spalten passen.') && await page.locator('.mat-picker__trigger').first().innerText().then(words => words.includes('Falkner Zwei')), 'the other profile whose columns fit is chosen already');
  await page.goto(HOME + delivery);
  check((await page.locator('.tf-title').innerText()).replace(/\s+/g, ' ') === 'Falkner Zu prüfen', 'looking for another one changes nothing');
  await press(page, '#release');
  await press(page, '[action$="handler=Profile"] button[type=submit]');
  await done(page);
  check((await page.locator('.tf-title').innerText()).includes('Falkner Zwei') && (await page.locator('.mat-timeline').innerText()).includes('Anderes Profil gesucht'), 'as soon as it is chosen the list belongs to it, and the history blames nobody');
  await page.goto(HOME + copy);
  await confirm(page, '#delete', '„Falkner Zwei“ löschen?');
  await page.goto(HOME + delivery);
  check((await page.locator('.mat-timeline').innerText()).includes('Profil Falkner Zwei wurde gelöscht'), 'a list whose profile is deleted says so');
}

/** A workbook with several sheets: the page says which one is read until somebody has said that it is the right one. */
async function sheets(browser, page) {
  await bring(page, path.join(__dirname, 'files', 'tannhof-werkzeuge.xlsx'));
  check((await text(page)).includes('Gelesen wird „Preise“, nicht '), 'before anything else the page says which sheet is read');
  await page.fill('[name=Name]', 'Tannhof Werkzeuge');
  await press(page, 'form:has([name=Name]) button[type=submit]');
  await calm(page);
  const bench = at(page).replace(/\/fields.*/, '');
  check(await page.locator('#list-right').count() === 1 && (await page.locator('.mat-crumbs').innerText()).includes('tannhof-werkzeuge.xlsx'), 'the workbench says it too, and which file is open');
  await tour(browser, [['workbench-sheets', `${bench}/reading`]], await page.context().storageState());
  await speak(page, 'de');
  await page.goto(`${HOME}${bench}/reading`);
  await calm(page);
  await answered(page, 'List', () => page.click('#list-right'));
  await calm(page);
  check(await page.locator('#list-right').count() === 0 && await page.inputValue('[name="File.List"]') !== '', 'one click settles it');
  await go(page, '#station-4');
  check((await text(page)).includes('Gewählt ist „Preise“, nicht gelesen: '), 'and afterwards it is only mentioned');
}

/** A list without a column that the profile needs. */
async function without(browser, page, other) {
  const { name, mimeType, buffer } = next();
  await send(page, { name: name.replace('2028', '2029'), mimeType, buffer: Buffer.from(buffer.toString().replace('Händlerpreis', 'EK')) });
  check((await page.locator('.tf-next-step').innerText()).includes('Händlerpreis') && await page.locator('.tf-put button[type=submit]').count() === 0, 'when a column is missing nothing can go out, and the page says which one');
  check(!(await text(page)).includes('ohne Preis netto'), 'and does not say once more for each article what that means');
  const delivery = at(page);
  await tour(browser, [['delivery-column-gone', delivery], ['home-waiting', '/'], ['deliveries-waiting', '/deliveries']], await page.context().storageState());
  await speak(page, 'de');
  await page.goto(HOME + delivery);
  await press(page, '[formaction$="handler=Open"]');
  await calm(page);
  await go(page, '#field-price_net');
  check(await page.locator('.tf-free button[value="EK"]').count() === 1, 'in the workbench the free columns are there to choose from');
  await tour(browser, [['workbench-column-gone', at(page)], ['output-column-gone', at(page).replace('fields/price_net', 'output')]], await page.context().storageState());
  await speak(page, 'de');
  await page.goto(HOME + delivery);
  await press(page, '[formaction$="handler=Open"]');
  await calm(page);
  await go(page, '#field-price_net');
  await go(page, '.tf-free button[value="EK"]');

  await page.goto(HOME + other);
  await press(page, '[formaction$="handler=Open"]');
  check((await page.locator('#asking').innerText()).includes('falkner_preisliste_2029.csv'), 'changes from another list are never taken along unasked');
  await lookAt(page, 'delivery-asking');
  await press(page, '#asking button[value=false]');
  await calm(page);
  check(await page.locator('.tf-savebar').count() === 0, 'and can be thrown away');
}

async function output(browser, page) {
  const old = await first(page);
  const delivery = await second(page);
  await anew(page);
  const again = await change(browser, page, delivery);
  const few = await send(page, half());
  const copy = await twin(page, few);
  await page.goto(HOME + few);
  await press(page, '#release');
  const open = at(page);
  check(open === few.replace('deliveries', 'import'), 'a list that was recognised wrongly can get another profile');
  await tour(browser, [['output-changed', `${again}/output`], ['workbench-savebar', `${again}/fields/name`], ['delivery-done', old], ['delivery-done-hints', delivery], ['result', `${delivery}/result`], ['rows', `${delivery}/rows`], ['choose-known', open]],
    await page.context().storageState());
  await speak(page, 'de');
  await together(browser, page, again, delivery);
  await done(page);
  check((await text(page)).includes('Zu prüfen') && (await text(page)).includes('Profil, Fassung 3') && await page.locator('.tf-files a').count() === 4, 'only saving exports nothing: the result is new, and the files of before are still there');
  await tour(browser, [['delivery-check', delivery]], await page.context().storageState());
  await speak(page, 'de');
  await wrong(page, open, copy);
  await without(browser, page, delivery);
  await sheets(browser, page);
}

module.exports = { output };
