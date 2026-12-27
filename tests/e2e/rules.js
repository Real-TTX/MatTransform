// Rules for whole rows, on a list and on its result: added from the catalogue, seen before they are there, moved, switched off, kept for other profiles. What the workbench counts is what the files hold.
'use strict';
const { HOME, SCREENS, LOCALES, check, open, at, press, text, focused, pick, tour, answered, leave, move, lookAt, speak } = require('./hands.js');
const { bring, calm, go, closed } = require('./workbench.js');

const chain = page => page.locator('.tf-chain').innerText();
const station = (page, at) => page.locator('.tf-station').nth(at).innerText();
const trial = page => page.locator('#step-dialog [data-part=trial]').innerText();

/** 43 rows: the group stands only in the first of ten, two articles are discontinued, three come twice with a newer price, one costs more than it is sold for, and one has no price. */
function catalogue(name, { asked = 'auf Anfrage', status = 'Status' } = {}) {
  const lines = [`Artikel-Nr.;Bezeichnung;Hersteller;Warengruppe;VPE;Händlerpreis;Währung;MwSt.;UVP;${status}`];
  const line = (number, net, group = '', state = 'lieferbar') => lines.push(`TH-${number};Laterne ${number};Tannhof;${group};1;${net};EUR;19 %;${number === 109 ? '1,00' : `${number * 2},00`};${state}`);
  for (let i = 1; i <= 40; i++) line(100 + i, i === 7 ? asked : `${i + 10},50`, i % 10 === 1 ? ['Garten', 'Haus', 'Hof', 'Keller'][(i - 1) / 10] : '', i % 20 === 5 ? 'ausgelaufen' : 'lieferbar');
  for (const i of [1, 2, 3]) line(100 + i, `${i + 20},00`);
  return { name, mimeType: 'text/csv', buffer: Buffer.from(lines.join('\r\n')) };
}

const offer = async (page, kind) => { await answered(page, 'RuleCatalog', () => page.click('#rule-new')); await answered(page, 'RuleChoose', () => page.click(`#step-dialog [value="${kind}"]`)); };
const type = (page, name, value) => answered(page, 'RuleTry', () => page.fill(`#step-dialog [name="${name}"]`, value));
const choose = (page, name, value) => answered(page, 'RuleTry', () => pick(page, name, value));
const put = async page => { await answered(page, 'RulePut', () => page.click('#step-dialog .mat-btn--primary')); await closed(page); await calm(page); };

/** The rows of the file. */
async function rows(page) {
  await go(page, '#station-1');
  check((await text(page)).includes('Noch keine Regel') && (await page.locator('.tf-grid--rules tbody tr').count()) > 10, 'the station for the rows shows the list, and has no rule yet');
  await lookAt(page, 'rows-empty');
  await answered(page, 'RuleCatalog', () => page.click('#rule-new'));
  await lookAt(page, 'rows-catalog');
  await answered(page, 'RuleChoose', () => page.click('#step-dialog [value=DropWhen]'));
  await choose(page, 'Of', 'Status');
  await choose(page, 'Comparison', /^ist$/);
  await type(page, 'Value', 'Ausgelaufen');
  check(/2 Zeilen fallen weg[^]*43 Zeilen geprüft[^]*TH-105[^]*TH-125/.test((await trial(page)).replace(/Laterne /g, 'TH-')), 'a rule shows which rows it leaves out before it is there');
  await lookAt(page, 'rows-dialog');
  await put(page);
  check(/2 Zeilen fallen weg/.test(await chain(page)) && await focused(page) === 'rule-0' && await page.locator('.tf-grid--rules tr.is-left').count() === 2, 'afterwards the same number stands at the rule, and the rows are crossed out');
  await offer(page, 'FillFromAbove');
  await choose(page, 'Of', 'Warengruppe');
  check((await trial(page)).includes('39 Zeilen geändert'), 'empty cells take the value from above');
  await lookAt(page, 'rows-fill');
  await put(page);
  check(/39 Zeilen geändert[^]*2 Zeilen fallen weg/.test(await chain(page)), 'and that comes first by itself, so that no group is lost with the row that holds it');
  await lookAt(page, 'rows-two');

  await answered(page, 'RuleSort', () => move(page, '#rule-move-0', 'ArrowDown'));
  await calm(page);
  check(/2 Zeilen fallen weg[^]*37 Zeilen geändert/.test(await chain(page)), 'moved with the keyboard, each rule counts what is left for it');
  await answered(page, 'RuleSort', () => move(page, '#rule-move-1', 'ArrowUp'));
  await answered(page, 'RuleSwitch', () => page.click('#rule-switch-1'));
  await calm(page);
  check((await chain(page)).includes('Ausgeschaltet') && !(await station(page, 1)).includes('weg'), 'a rule that is switched off does nothing');
  await answered(page, 'RuleSwitch', () => page.click('#rule-switch-1'));
  await calm(page);
}

/** What a rule needs is chosen from fields here, and a rule is kept for other profiles. */
async function result(page) {
  await go(page, '#station-3');
  await offer(page, 'DropRepeated');
  check(/3 Zeilen fallen weg/.test(await trial(page)) && (await page.locator('#step-dialog').innerText()).includes('Bestellnummer'), 'articles that come twice are found by their number without a word');
  await lookAt(page, 'result-dialog');
  await put(page);
  await offer(page, 'ReportHigher');
  await lookAt(page, 'result-higher');
  await answered(page, 'RuleTry', () => page.click('#step-dialog .mat-check:has-text("Preis netto")'));
  await choose(page, 'Than', 'UVP');
  check((await trial(page)).includes('1 Zeile mit Hinweis'), 'a purchase price above the selling price is noticed');
  await put(page);
  await offer(page, 'SortTiers');
  await lookAt(page, 'result-tiers');
  await leave(page);
  await offer(page, 'DropWhen');
  await choose(page, 'Of', 'Preis netto');
  await choose(page, 'Comparison', /^ist größer als$/);
  await type(page, 'Value', '900');
  check((await trial(page)).includes('Bewirkt hier nichts'), 'a rule that does nothing says so');
  await answered(page, 'RuleKeep', () => page.click('#step-dialog [formaction$="handler=RuleKeep"]'));
  await page.fill('#keep-dialog [name=Name]', 'Ohne teure Artikel');
  await lookAt(page, 'result-keep');
  await answered(page, 'RuleKept', () => page.click('#keep-dialog .mat-btn--primary'));
  await calm(page);
  check((await chain(page)).includes('Ohne teure Artikel') && (await text(page)).includes('Regel gespeichert und hier eingesetzt.'), 'a rule is kept under a name, and the profile uses it from there');
  await lookAt(page, 'result-three');
}

/** An error is solved with one click, and the files hold what the workbench has counted. */
async function solve(page) {
  await go(page, '#station-2');
  await go(page, '#field-price_net');
  await lookAt(page, 'solve');
  await answered(page, 'Advise', () => page.locator('[name=advice]:visible', { hasText: 'Zeilen weglassen' }).click());
  await calm(page);
  check(!(await text(page)).includes('keine Zahl') && /3 weg/.test(await station(page, 1)), 'an error is solved by leaving its row out, and the station for the rows says so');
  await lookAt(page, 'solved');
  await go(page, '#station-4');
  const out = await text(page);
  check(/2 Zeilen[^]*1 Zeile[^]*3 Zeilen[^]*37\s+Artikel bereit\s+6 Zeilen lässt eine Regel weg/.test(out), 'before they go out it says how many articles there are, and how many each rule leaves out');
  await lookAt(page, 'out-rules');
  await Promise.all([page.waitForURL(/\/deliveries\/\d+$/), page.click('#next')]);
  await page.locator('.tf-files').waitFor();
  const told = await text(page);
  check(/37/.test(told) && /6[^]*weg/.test(told) && !/fehlerhaft/i.test(told), 'the delivery counts the same, and none of them as wrong');
  return at(page);
}

/** The same supplier sends lists that do not fit: the page names what it is, and one click leads there. */
async function mend(page) {
  const send = async file => {
    await bring(page, file);
    await press(page, '[action$="handler=Profile"] button[type=submit]');
    await page.waitForFunction(() => /Zu prüfen|kann nicht/.test(document.querySelector('main').innerText));
    return at(page);
  };
  const wrong = await send(catalogue('tannhof_februar.csv', { asked: 'Preis folgt' }));
  check(/5 Zeilen lässt eine Regel weg[^]*37\s+Artikel, 1 Zeile bleibt draußen/.test(await text(page)) && /einmal keine Zahl, z. B. „Preis folgt“/.test(await text(page)), 'in the next list one row stays out because of its price, and five because of the rules');

  const missing = await send(catalogue('tannhof_ohne_status.csv', { status: 'Zustand' }));
  check((await page.locator('main .mat-alert--danger').innerText()).includes('Zeile weglassen, wenn Status „Ausgelaufen“ ist: Die Spalte „Status“ fehlt'), 'without the column of a rule nothing goes out, and the page names it');
  await press(page, 'main .mat-alert--danger button');
  await calm(page);
  check(/\/rows$/.test(at(page)) && /Status[^]*fehlt/.test(await chain(page)), 'and a click leads to that rule');
  return [wrong, missing];
}

/** Rules in the collection. */
async function collection(page) {
  await page.goto(HOME + '/rules/new');
  await page.fill('[name=Name]', 'Nur lieferbare Artikel');
  await answered(page, 'Probe', () => pick(page, 'Stage', 'Zeilen'));
  await answered(page, 'Probe', () => pick(page, 'Kind', /behalten, wenn/));
  check(!(await text(page)).includes('fehlt'), 'the form of a rule for rows is there as soon as somebody chooses it');
  await answered(page, 'Probe', () => pick(page, 'Delivery', 'februar'));
  await answered(page, 'Probe', () => pick(page, 'Of', 'Status'));
  await answered(page, 'Probe', () => pick(page, 'Comparison', /^ist$/));
  await answered(page, 'Probe', () => page.fill('[name=Value]', 'lieferbar'));
  await lookAt(page, 'rule-rows');
  await press(page, '#rule .mat-btn--primary');
  check(at(page) === '/rules' && (await text(page)).includes('Nur lieferbare Artikel'), 'a rule for rows is made in the collection and tried with a list that came in');
}

/** On a phone every kind of rule can be added, changed and removed. */
async function phone(browser, state, bench) {
  const context = await browser.newContext({ ...SCREENS[390], locale: LOCALES.de, storageState: state, reducedMotion: 'reduce' });
  const page = await open(context);
  const left = [];
  let tried = 0;
  for (const place of ['rows', 'result']) {
    await page.goto(`${HOME}${bench}/${place}`);
    await calm(page);
    const count = () => page.locator('.tf-chain [data-item-key]').count();
    await answered(page, 'RuleCatalog', () => page.click('#rule-new'));
    const all = await page.locator('#step-dialog .tf-offer').evaluateAll(all => all.map(one => one.value));
    await page.click('#step-dialog [data-dialog-close]');
    await closed(page);
    for (const kind of all) {
      tried++;
      const before = await count();
      await offer(page, kind);
      for (const name of ['Of', 'Than', 'Rule']) if (await page.locator(`#step-dialog [name="${name}"]`).count() && !await page.inputValue(`#step-dialog [name="${name}"]`)) { await page.locator('#step-dialog .mat-field', { has: page.locator(`[name="${name}"]`) }).locator('.mat-picker__trigger').click(); await page.locator('[role=option]:visible').last().click(); }
      if (await page.locator('#step-dialog [name=Value]:visible').count()) await page.fill('#step-dialog [name=Value]', '1');
      if (await page.locator('#step-dialog [name=From][type=checkbox]').count()) await page.locator('#step-dialog .mat-check').first().click();
      await put(page);
      if (await count() !== before + 1) { left.push(kind); continue; }
      const id = await focused(page);
      await answered(page, 'RuleOpen', () => page.click(`#${id}`));
      await answered(page, 'RuleRemove', () => page.click('#step-dialog .mat-btn--danger'));
      await closed(page);
      await calm(page);
      if (await count() !== before) left.push(`${kind} stays`);
    }
  }
  check(tried > 12 && left.length === 0, `on a phone each of the ${tried} rules can be added, opened and removed ${left.join(', ')}`);
  await context.close();
}

async function rules(browser, page) {
  await speak(page, 'de');
  await bring(page, catalogue('tannhof_katalog.csv'));
  await page.fill('[name=Name]', 'Tannhof Katalog');
  await press(page, 'form:has([name=Name]) button[type=submit]');
  await calm(page);
  await rows(page);
  await result(page);
  const done = await solve(page);
  const [wrong, missing] = await mend(page);
  await collection(page);
  await bring(page, catalogue('pellin_katalog.csv'));
  await page.fill('[name=Name]', 'Pellin Katalog');
  await press(page, 'form:has([name=Name]) button[type=submit]');
  await calm(page);
  const bench = at(page).replace(/\/fields.*/, '');
  const state = await page.context().storageState();
  await phone(browser, state, bench);
  await page.goto(HOME + '/rules');
  const [row, kept] = await Promise.all(['Nur lieferbare Artikel', 'Ohne teure Artikel'].map(name => page.locator('main a[href^="/rules/"]', { hasText: name }).getAttribute('href')));
  await tour(browser, [['bench-rows', `${bench}/rows`], ['bench-result', `${bench}/result`], ['delivery-rules', done], ['delivery-mend', wrong], ['delivery-mend-rows', wrong + '/rows'], ['delivery-missing', missing],
    ['rule-row', row], ['rule-result', kept]], state);
  await speak(page, 'de');
}

module.exports = { rules };
