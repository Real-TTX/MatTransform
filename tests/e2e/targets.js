// The build pages: the sample target, its fields and words, a file with its live preview, and a rule that is put together from steps.
'use strict';
const { HOME, SCREENS, LOCALES, problems, check, open, at, press, save, text, told, focused, confirm, shoot, pick, tour } = require('./hands.js');
const { inspect } = require('./look.js');

const TARGET = '/targets/1';
const preview = page => page.locator('.tf-preview').innerText();
const chain = page => page.locator('.tf-chain').innerText();
const results = page => page.locator('.tf-probe--choose td:last-child').allInnerTexts();

/** Does something that makes the page ask the server, and waits until the answer stands there. */
async function answered(page, handler, act) {
  await Promise.all([page.waitForResponse(answer => answer.url().endsWith(`handler=${handler}`) && answer.ok()), act()]);
  await page.waitForTimeout(80);
}

/** Moves a row with the keyboard: picks it up, goes there, puts it down. */
async function move(page, handle, key) {
  await page.focus(handle);
  for (const one of [' ', key, ' ']) await page.keyboard.press(one);
}

/** Opens the list of steps, chooses one, fills in its form and adds it. */
async function add(page, step, fields) {
  await answered(page, 'Catalog', () => page.click('#step-new'));
  await answered(page, 'Choose', () => page.click(`#step-dialog [value="${step}"]`));
  if (!fields) return;
  for (const [name, value] of Object.entries(fields)) await answered(page, 'Try', () => page.fill(`#step-dialog [name="${name}"]`, value));
  await answered(page, 'Put', () => page.click('#step-dialog .mat-btn--primary'));
}

/** Looks at an open dialog at each width, light and dark. */
async function lookAt(page, name) {
  for (const [width, screen] of Object.entries(SCREENS)) {
    await page.setViewportSize(screen.viewport);
    for (const colorScheme of ['light', 'dark']) {
      await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
      await page.waitForTimeout(150);
      const picture = `${name}-de-${width}-${colorScheme}`;
      await shoot(page, picture, false);
      for (const words of (await page.evaluate(inspect, 'de')).filter(words => !words.startsWith('too small'))) problems.push(`${picture}: ${words}`);
    }
  }
  await page.setViewportSize(SCREENS[1440].viewport);
  await page.emulateMedia({ colorScheme: 'light', reducedMotion: 'reduce' });
}

async function fields(page) {
  await page.goto(HOME + '/targets');
  check((await text(page)).includes('Artikel für den Webshop'), 'a new installation has a sample target');
  await press(page, '.mat-item__main');
  check(await page.locator('.mat-item').count() === 27, 'it has 27 fields');

  await answered(page, 'Order', () => move(page, '#move-brand', 'ArrowUp'));
  const names = await page.locator('[data-part=Article] .mat-item__title').allInnerTexts();
  check(names.indexOf('Marke') === 2 && await focused(page) === 'move-brand', 'a field moves up with the keyboard, and the cursor stays with it');
  await page.reload();
  check((await page.locator('[data-part=Article] .mat-item__title').allInnerTexts()).indexOf('Marke') === 2, 'and the order is stored');

  await press(page, 'a[href$="/fields/price_net"]');
  await page.fill('[name=Name]', '');
  await page.locator('.mat-btn--primary').click();
  check(await page.locator('.mat-field.is-invalid').count() === 1, 'a field without a name is not sent');
  await page.fill('[name=Name]', 'EK netto');
  await page.locator('a', { hasText: 'Zurück' }).click();
  await page.locator('.mat-dialog', { hasText: 'Änderungen verwerfen?' }).waitFor();
  await page.waitForTimeout(300);
  await shoot(page, 'leave-de-1440-light', false);
  await page.locator('.mat-dialog .mat-btn--secondary').click();
  check(at(page).endsWith('/price_net') && await page.inputValue('[name=Name]') === 'EK netto', 'whoever leaves with something typed is asked and can stay');
  await press(page, 'button.tf-next');
  check(at(page).endsWith('/currency') && await told(page, 'Feld gespeichert.'), 'save and next opens the next field');
  await press(page, 'a:has-text("Zurück")');
  check((await text(page)).includes('EK netto'), 'the new name stands in the list, and nothing asks when nothing was typed');

  await press(page, 'a[href$="/fields/new"]');
  await page.fill('[name=Name]', 'Farbe');
  await page.fill('[name=TechnicalName]', 'sku');
  await save(page);
  check(await page.locator('[name=TechnicalName][aria-invalid=true]').count() === 1, 'a name that exists already is refused at its field');
  await shoot(page, 'field-mistake-de-1440-light');
  await page.fill('[name=TechnicalName]', 'color');
  await save(page);
  check(at(page) === TARGET && await page.locator('.mat-item').count() === 28, 'a new field stands in the list');
  await press(page, 'li:has-text("Farbe") a');
  await confirm(page, '.mat-btn--danger', '„Farbe“ löschen?', 'field-delete-de-1440-light');
  check(await page.locator('.mat-item').count() === 27 && await told(page, 'Feld gelöscht.'), 'and after a question it is gone');
}

async function words(page) {
  await page.goto(HOME + TARGET + '/words/new');
  await page.fill('[name=Column]', 'Listenpreis*');
  await pick(page, 'Field', 'UVP');
  await save(page);
  check((await text(page)).includes('Listenpreis*'), 'a new word stands in the dictionary');
}

async function outputs(page) {
  await page.goto(HOME + TARGET + '/outputs/1');
  check((await preview(page)).includes('F-4410;Ordner A4 breit, blau;Falkner'), 'the preview shows the file');
  await answered(page, 'Preview', () => pick(page, 'Csv.Separator', 'Komma'));
  check((await preview(page)).includes('F-4410,"Ordner A4 breit, blau",Falkner'), 'and follows another separator at once');
  await answered(page, 'Preview', () => page.click('label:has([value=Json])'));
  check((await preview(page)).includes('"sku": "F-4410"') && !await page.locator('[name="Csv.Separator"]').isVisible(), 'another format shows its own settings and file');
  await answered(page, 'Preview', () => pick(page, 'Json.Within', 'Eigene Vorlage'));
  await answered(page, 'Preview', () => page.fill('[name="Json.Template"]', '{ "artikel": '));
  check((await preview(page)).includes('Die Vorlage hat in Zeile 1 einen Fehler'), 'a broken template is told in words');
  await shoot(page, 'output-mistake-de-1440-light');
  await answered(page, 'Preview', () => page.fill('[name="Json.Template"]', '{ "artikel": [] }'));
  check((await preview(page)).includes('"artikel": ['), 'and the articles stand in the template');
  await answered(page, 'Preview', () => page.click('label:has([value=Csv])'));

  await answered(page, 'Add', () => pick(page, 'Add', 'Einheit'));
  check((await preview(page)).includes('valid_from,unit'), 'a chosen field stands in the file');
  await answered(page, 'Preview', () => move(page, '#move-unit', 'Home'));
  check((await preview(page)).includes('unit,sku,name'), 'it can be moved to the front');
  await answered(page, 'Remove', () => page.click('[name=Remove][value=unit]'));
  check(!(await preview(page)).includes('unit'), 'and taken out again');
  check(await focused(page) === 'remove-sku', 'the cursor stands at the next field then');
  await page.click('.mat-nav__item[href="/rules"]');
  await page.locator('.mat-dialog', { hasText: 'Änderungen verwerfen?' }).waitFor();
  await page.keyboard.press('Escape');
  await page.focus('[name=Name]');
  await Promise.all([page.waitForNavigation(), page.keyboard.press('Enter')]);
  check(at(page) === TARGET + '/outputs' && await told(page, 'Ausgabe gespeichert.'), 'Enter in the name saves the output');
  check((await text(page)).includes('CSV, 8 Felder'), 'with all its fields');
}

/** Sends the form of the rule with the longest list of words that a step may have, as its dialog does: once to open it and once to change it. */
const longList = page => page.evaluate(async () => {
  const pairs = Array.from({ length: 5000 }, (_, at) => ({ from: `Lieferzeit in Wochen, Stufe ${at}`, to: `Deutsch übersetzt mit Umlauten äöü ${at}` }));
  const form = new FormData(document.querySelector('#rule'));
  form.set('Document', JSON.stringify({ steps: [{ step: 'translate', words: pairs }] }));
  form.set('At', '0');
  const send = async handler => (await fetch(`/rules/new?handler=${handler}`, { method: 'POST', body: new URLSearchParams(form) })).status;
  const opened = await send('Open');
  for (const [name, value] of [['Offer', 'Translate'], ['Kind', 'Translate'], ...pairs.flatMap(pair => [['From', pair.from], ['To', pair.to]])]) form.append(name, value);
  return [opened, await send('Put')];
});

async function rules(page) {
  await page.goto(HOME + '/rules/new');
  await answered(page, 'Probe', () => page.fill('[name=TestValues]', '1.249,00 €\n  EUR 14,20\n\nauf Anfrage\n12.50'));
  await page.fill('[name=Name]', 'Deutsche Preise lesen');
  await answered(page, 'Catalog', () => page.click('#step-new'));
  await lookAt(page, 'step-catalog');
  await answered(page, 'Choose', () => page.click('#step-dialog [value="ReadNumber.German"]'));
  check(await page.locator('#step-dialog').count() === 0 || !await page.locator('#step-dialog').isVisible(), 'a step without settings is there at once');
  await add(page, 'RemoveText', { Text: 'EUR' });
  check(/entfernen[^]*Zahl lesen/.test(await chain(page)), 'a step for text goes in front of the one that reads the number');
  check(await focused(page) === 'step-0', 'and the cursor stands at the new step');
  await add(page, 'RemoveText', { Text: '€' });
  await add(page, 'EmptyWhen', { Text: 'auf Anfrage' });
  check((await results(page)).join('|') === '1.249|14,2|leer|leer|„12.50“ ist englisch geschrieben', 'each value shows what comes out, also an empty line between');
  await answered(page, 'Probe', () => page.locator('label:has(#line-1)').click());
  check((await chain(page)).includes('EUR 14,20'), 'the chain follows the chosen value');

  await answered(page, 'Catalog', () => page.click('#step-new'));
  await answered(page, 'Choose', () => page.click('#step-dialog [value=Calculate]'));
  await answered(page, 'Try', () => page.fill('#step-dialog [name=By]', '10'));
  check((await page.locator('#step-dialog .tf-probe').innerText()).includes('1,42'), 'a step shows what it will do before it is added');
  await lookAt(page, 'step-calculate');
  await answered(page, 'Put', async () => { await page.fill('#step-dialog [name=By]', 'viel'); await page.click('#step-dialog .mat-btn--primary'); });
  check(await page.locator('#step-dialog .is-invalid').count() === 1, 'a mistake stands at its field in the dialog');
  await page.keyboard.press('Escape');
  await page.waitForTimeout(300);
  check(!(await text(page)).includes('Bitte prüfen') && await focused(page) === 'step-new', 'and is gone with the dialog, with the cursor back on the page');
  await answered(page, 'Catalog', () => page.click('#step-new'));
  await answered(page, 'Choose', () => page.click('#step-dialog [value=Translate]'));
  await page.fill('#step-dialog [name=From]', 'EUR');
  await answered(page, 'Try', () => page.fill('#step-dialog [name=To]', 'Euro'));
  await page.click('[data-add-line]');
  await page.keyboard.type('CHF');
  await lookAt(page, 'step-words');
  await page.click('#step-dialog [data-dialog-close]');

  await answered(page, 'Switch', () => page.click('#switch-0'));
  check((await chain(page)).includes('Ausgeschaltet') && (await results(page))[1] === '„EUR 14,20“ ist keine Zahl', 'a step can be switched off');
  await lookAt(page, 'rule-steps');
  await answered(page, 'Switch', () => page.click('#switch-0'));
  await answered(page, 'Open', () => page.click('#step-0'));
  await answered(page, 'Remove', () => page.click('#step-dialog .mat-btn--danger'));
  check(await page.locator('.tf-chain .mat-item').count() === 3, 'and taken out');
  check(await focused(page) === 'step-0', 'the cursor stands at the next step then');
  check((await longList(page)).join() === '200,200', 'a list of 5,000 words can be opened and changed');
  await page.focus('[name=Name]');
  await Promise.all([page.waitForNavigation(), page.keyboard.press('Enter')]);
  check(at(page) === '/rules' && (await text(page)).includes('Deutsche Preise lesen'), 'the rule is saved');
}

async function targets(browser, page) {
  await fields(page);
  await words(page);
  await outputs(page);
  await rules(page);
  const state = await page.context().storageState();
  await tour(browser, [['targets', '/targets'], ['target-new', '/targets/new'], ['target', TARGET], ['target-words', TARGET + '/words'], ['target-outputs', TARGET + '/outputs'], ['target-details', TARGET + '/details'],
    ['field', TARGET + '/fields/price_list'], ['word', TARGET + '/words/new'], ['output-csv', TARGET + '/outputs/1'], ['output-json', TARGET + '/outputs/2'], ['output-xml', TARGET + '/outputs/3'],
    ['output-new', TARGET + '/outputs/new'], ['rules', '/rules'], ['rule', '/rules/2'], ['rule-new', '/rules/new']], state);
}

module.exports = { targets };
