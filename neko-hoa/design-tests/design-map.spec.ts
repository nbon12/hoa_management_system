import { expect, test } from '@playwright/test';
import { existsSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { REPO } from './checks';
import { allScreens, map } from './design-map';

const read = (path: string) => readFileSync(join(REPO, path), 'utf8');
const JOURNEYS = ['set-up-a-community', 'add-homes', 'charge-dues', 'collect-a-payment', 'post-news-and-events', 'handle-a-violation', 'recover-an-account'];

/** "## Add homes" → "add-homes", and its text up to the next flow. */
const flows = new Map(read(map.flows).split(/^## /m).slice(1).map(part => [part.split('\n')[0].trim().toLowerCase().replace(/ /g, '-'), part]));

test('US1-AS1: every chunk of the MVP plan is in the map once, with screens or a reason for none', () => {
  const planned = [...read('docs/mvp/plan.md').matchAll(/^\| (M\d\d) .*?\[#(\d+)\]/gm)].map(m => `${m[1]} #${m[2]}`);
  expect(planned.length).toBe(13);
  expect(map.chunks.map(c => `${c.id} #${c.issue}`).sort()).toEqual(planned.sort());
  for (const chunk of map.chunks) {
    const screens = chunk.screens?.length ?? 0;
    expect(screens > 0 !== !!chunk.noScreens?.trim(), `${chunk.id} has screens or a reason, not both`).toBe(true);
  }
});

test('US1-AS2: every screen has an address, a role, a flow that exists and an artboard that exists', () => {
  expect(allScreens.length).toBeGreaterThan(0);
  for (const s of allScreens) {
    expect(s.routes.length, `${s.title}: address`).toBeGreaterThan(0);
    for (const route of s.routes) expect(route).toMatch(/^\/[a-z]/);
    expect(s.roles.length, `${s.title}: roles`).toBeGreaterThan(0);
    expect([...flows.keys()], `${s.title}: flow`).toContain(s.flow);
    expect(existsSync(join(REPO, s.artboard)), `${s.title}: ${s.artboard}`).toBe(true);
  }
});

test('US1-AS4: a screen that loads data shows loading, error and no permission', () => {
  // These save something without loading a record first, so they have nothing to wait for.
  const nothingToLoad = ['Import homes', 'Record a violation', 'Forgot your password', 'Choose a new password', 'Change your password',
    'Add community', 'An invitation', 'Company sign-in', 'Signed in without a home'];
  for (const s of allScreens.filter(x => !nothingToLoad.includes(x.title))) {
    expect(s.states, s.title).toEqual(expect.arrayContaining(['loading', 'error', 'denied']));
  }
  for (const title of ['Homes and owners', 'Balances', 'Announcements and events', 'Violations', 'Portfolio', 'Community home']) {
    expect(allScreens.find(s => s.title === title)?.states, title).toContain('empty');
  }
});

test('FR-002: each of the seven journeys says where it starts, what can go wrong and where it ends', () => {
  expect([...flows.keys()]).toEqual(JOURNEYS);
  for (const [name, text] of flows) {
    for (const part of ['**From:**', '```mermaid', 'What can go wrong', '**Ends:**']) expect(text, `${name}: ${part}`).toContain(part);
  }
});

test('FR-001: the inventory lists every screen of the map', () => {
  const inventory = read('specs/037-mvp-design-foundation/design/inventory.md');
  for (const s of allScreens) expect(inventory, s.title).toContain(`| ${s.title} |`);
  for (const area of ['### Resident', '### Board mode', '### Company area', '### Account menu']) expect(inventory).toContain(area);
});

test('#441: every screen requirement of spec 030 cites a drawing that exists, and none still waits for one', () => {
  const folder = 'specs/030-company-administration';
  const spec = read(`${folder}/spec.md`);
  expect(spec).not.toContain('[no WFb]');
  const cited = new Set([...spec.matchAll(/\]\(\.\/(design\/artboards\/[a-z-]+\.html)\)/g)].map(m => m[1]));
  for (const path of cited) expect(existsSync(join(REPO, folder, path)), path).toBe(true);
  // …and each of the chunk's screens is cited.
  const screens = map.chunks.find(c => c.id === 'M11')!.screens!.map(s => s.artboard.replace(`${folder}/`, ''));
  expect([...cited]).toEqual(expect.arrayContaining(screens));
});
