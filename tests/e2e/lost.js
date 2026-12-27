// The workbench on a bad day: the network goes away, somebody is quicker than the server, and a change is refused. What stands on the page is always what is stored, or the page says that it is not.
'use strict';
const { check, open, text, focused, shoot, pick, answered, move, add } = require('./hands.js');

const calm = page => page.waitForFunction(() => !document.body.classList.contains('is-busy') && !document.querySelector('[data-counting]:not([data-counting=""])'));
const steps = page => page.locator('.tf-chain [data-item-key]').evaluateAll(all => all.map(one => one.querySelector('strong').innerText + (one.classList.contains('is-off') ? ' off' : '')));
const same = (one, other) => JSON.stringify(one) === JSON.stringify(other);
const stored = async page => { await page.reload(); await calm(page); return steps(page); };

/** The network as it is at the moment: away, or slow. */
async function network(page) {
  const net = { off: false, delay: 0 };
  await page.route('**/workbench/**', async route => {
    if (net.off) return route.abort('internetdisconnected');
    if (net.delay) await new Promise(done => setTimeout(done, net.delay));
    return route.continue();
  });
  return net;
}

/** A second click before the first one has its answer. */
async function quick(page, net) {
  const before = await steps(page);
  net.delay = 300;
  await page.click('#switch-0');
  check(await page.locator('#switch-0.is-sent').count() === 1, 'a button shows at once that it was pressed');
  await page.click('#switch-1');
  await calm(page);
  const after = await steps(page);
  check(same(after.map(one => one.endsWith(' off')), before.map((_, i) => i < 2)), 'two quick clicks on two steps both count');
  await page.click('#switch-0');
  await page.click('#switch-1');
  await move(page, '#move-0', 'ArrowDown');
  await move(page, '#move-0', 'ArrowUp');
  await calm(page);
  check(same(await steps(page), before) && !(await text(page)).includes('an anderer Stelle'), 'sorting twice at once brings the steps back');
  net.delay = 0;
  check(same(await stored(page), before), 'and that is what is stored');
}

async function away(page, net) {
  page.expectsErrors = true;
  const before = await steps(page);
  const column = await page.inputValue('[name=Source]');
  net.off = true;
  await page.click('#switch-0');
  const note = page.locator('main [role=alert]', { hasText: 'Keine Verbindung.' });
  await note.waitFor();
  check((await note.innerText()).includes('noch nicht gespeichert') && same(await steps(page), before) && !(await text(page)).includes('Alles gespeichert'), 'without a network the page says that the change is not stored, and does not show it');
  await shoot(page, 'workbench-away-de-1440-light', false);
  await page.click('#switch-1');
  net.off = false;
  await note.locator('[data-again-now]').click();
  await calm(page);
  const after = await steps(page);
  check(await note.count() === 0 && after[0].endsWith(' off') && after[1].endsWith(' off'), 'once it is back both changes arrive, and the message goes away');
  check(same(await stored(page), after), 'nothing of it is only on the screen');
  await page.click('#switch-0');
  await page.click('#switch-1');
  await calm(page);

  // the answer gets lost, not the change
  let eaten = 0;
  const eat = async route => { if (eaten++) return route.fallback(); await route.fetch(); return route.abort('connectionreset'); };
  await page.route('**/*handler=Switch', eat);
  await page.click('#switch-0');
  await note.waitFor();
  await note.locator('[data-again-now]').click();
  await calm(page);
  check(eaten === 2 && (await steps(page))[0].endsWith(' off') && (await text(page)).includes('Hier steht, was gespeichert ist.'), 'a change whose answer got lost is stored once');
  await page.unroute('**/*handler=Switch', eat);
  await page.click('#switch-0');
  await calm(page);
  check(!(await text(page)).includes('Hier steht, was gespeichert ist.') && same(await steps(page), before), 'and the next one clears the message');

  // a server that breaks down
  const broken = route => route.fulfill({ status: 500, body: '' });
  await page.route('**/*handler=Column', broken);
  await pick(page, 'Source', 'UVP');
  await page.locator('.mat-toast').waitFor();
  await calm(page);
  check(await page.inputValue('[name=Source]') === column, 'after a failure the column is the one that is stored');
  await page.unroute('**/*handler=Column', broken);
  page.expectsErrors = false;
}

/** Signed out in another window: only what has arrived is called stored. */
async function signedOut(page) {
  const context = page.context();
  const cookies = await context.cookies();
  await context.clearCookies();
  await page.click('#field-name');
  const note = page.locator('main [role=alert]', { hasText: 'Du bist abgemeldet.' });
  await note.waitFor();
  check((await note.innerText()).includes('Deine Änderungen sind gespeichert.'), 'whoever is signed out while looking around has lost nothing');
  await page.click('#switch-0');
  await note.filter({ hasText: 'ist nicht gespeichert' }).waitFor();
  check((await note.locator('a').getAttribute('href')).startsWith('/login?returnUrl='), 'a change that did not arrive is called so, and the way back leads to the same field');
  await context.addCookies(cookies);
  await page.reload();
  await calm(page);
}

/** Another window was quicker: what stands in the dialog stays. */
async function refused(page) {
  const other = await open(page.context());
  await other.goto(page.url());
  await calm(other);
  await answered(page, 'Catalog', () => page.click('#step-new'));
  await answered(page, 'Choose', () => page.click('#step-dialog [value=EmptyWhen]'));
  await answered(page, 'Try', () => page.fill('#step-dialog [name=Text]', 'Tagespreis'));
  await add(other, 'RoundTo', { Places: '1' });
  await calm(other);
  await answered(page, 'Put', () => page.click('#step-dialog .mat-btn--primary'));
  await calm(page);
  check(await page.locator('#step-dialog[open]').count() === 1 && await page.inputValue('#step-dialog [name=Text]') === 'Tagespreis' && (await page.locator('#step-dialog').innerText()).includes('an anderer Stelle geändert'), 'a refused dialog stays open with everything that was typed, and says why');
  await shoot(page, 'workbench-refused-de-1440-light', false);
  await answered(page, 'Put', () => page.click('#step-dialog .mat-btn--primary'));
  await calm(page);
  const all = await steps(page);
  check(await page.locator('#step-dialog[open]').count() === 0 && all.some(one => one.includes('Tagespreis')) && all.some(one => one.includes('1 Stelle')), 'the second try stores it beside what the other one has done');
  for (const words of ['Tagespreis', '1 Stelle']) {
    await answered(page, 'Open', () => page.locator('.tf-chain [data-item-key]', { hasText: words }).locator('.tf-chain__open').click());
    await answered(page, 'Remove', () => page.click('#step-dialog .mat-btn--danger'));
    await calm(page);
  }
  check(/^step-/.test(await focused(page)), 'after removing a step the cursor stands at the next one');
  await other.close();
}

/** Begins and ends on a field with two steps. */
async function lost(page) {
  const net = await network(page);
  await quick(page, net);
  await away(page, net);
  await signedOut(page);
  await refused(page);
  await page.unroute('**/workbench/**');
}

module.exports = { lost };
