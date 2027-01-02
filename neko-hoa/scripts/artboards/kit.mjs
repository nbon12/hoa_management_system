// 037: building blocks for artboards. A spec's `design/screens.mjs` default-exports a function that
// gets this kit and returns its screens; `npm run artboards -- <design folder>` writes one
// self-contained HTML file per screen. The markup matches the shared components (src/app/shared), so
// an artboard shows what the built screen will look like. See specs/037-…/design/patterns.md.

let uid = 0;
const nextId = prefix => `${prefix}-${++uid}`;

export const esc = value => String(value ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);

// ── navigation, per area ─────────────────────────────────────────────────────

const LOCK = '<span aria-hidden="true">🔒</span><span class="sr-only">, not available to your role</span>';

export const NAV = {
  resident: [
    [null, ['Dashboard']],
    ['Payments', ['Statement', 'One-time', 'Recurring']],
    ['Property', ['Info', 'Owner', 'Directory', 'Architectural requests']],
    ['Community', ['Announcements', 'Calendar', 'Violations', 'Documents', 'Ask your documents', 'Connect your AI']],
  ],
  board: [
    [null, ['Add community', 'Community Home']],
    ['Community management', ['Architectural Applications', 'Announcements and events', 'Violations', 'Documents', 'Ask your documents', 'Community settings']],
    ['Finance', ['Balances']],
    [null, ['Connect your AI']],
  ],
  company: [[null, ['Portfolio', 'Add community', 'Company defaults', 'Company administrators', 'Connect your AI']]],
};

/** What a role can't open in board mode is shown with a lock (spec 025 FR-040). */
const LOCKED = {
  'Community Manager': [],
  'Board Member': ['Add community', 'Community settings'],
  Accountant: ['Add community', 'Community settings', 'Architectural Applications', 'Announcements and events', 'Violations', 'Documents'],
};

function sideNav(area, current, role) {
  const locked = LOCKED[role] ?? [];
  const items = NAV[area].map(([group, labels]) => (group ? `<div class="shell__side-group">${group}</div>` : '') + labels.map(label =>
    locked.includes(label)
      ? `<div class="shell__side-item shell__side-item--disabled shell__side-item--locked"><span style="flex:1">${label}</span>${LOCK}</div>`
      : `<a class="shell__side-item${label === current ? ' shell__side-item--active' : ''}" href="#"${label === current ? ' aria-current="page"' : ''}>${label}</a>`).join('')).join('');
  return `<aside class="shell__side"><nav class="shell__nav" aria-label="Main">${items}</nav></aside>`;
}

// ── small parts ──────────────────────────────────────────────────────────────

export const button = (label, { kind = '', name = '', disabled = false } = {}) =>
  `<button type="button" class="btn${kind ? ` btn--${kind}` : ''}"${name ? ` aria-label="${esc(name)}"` : ''}${disabled ? ' disabled' : ''}>${esc(label)}</button>`;
export const link = (label, name) => `<a class="link" href="#"${name ? ` aria-label="${esc(name)}"` : ''}>${esc(label)}</a>`;
export const pill = (label, kind = '') => `<span class="pill${kind ? ` pill--${kind}` : ''}">${esc(label)}</span>`;
export const muted = text => `<p class="muted">${esc(text)}</p>`;
export const alert = (text, kind = 'error') => `<div class="alert alert--${kind}" role="${kind === 'error' ? 'alert' : 'status'}"><span>${esc(text)}</span></div>`;
export const card = (title, body, level = 2) => `<section class="card"><h${level} class="section-title">${esc(title)}</h${level}>${body}</section>`;
export const cols = (...parts) => `<div class="ab-cols">${parts.join('')}</div>`;

export const header = (title, { intro = '', actions = [], crumbs = null } = {}) => `
  ${crumbs ? `<nav aria-label="Breadcrumb"><p class="muted">${crumbs.map((c, i) => i < crumbs.length - 1 ? `${link(c)} <span aria-hidden="true">›</span> ` : `<span aria-current="page">${esc(c)}</span>`).join('')}</p></nav>` : ''}
  <div class="page-header"><h1 class="page-title">${esc(title)}</h1><div class="page-header__actions">${actions.join('')}</div></div>
  ${intro ? muted(intro) : ''}`;

/** A definition list: the read view of a record. */
export const facts = pairs => `<dl class="ab-facts">${pairs.map(([k, v]) => `<div><dt>${esc(k)}</dt><dd>${v}</dd></div>`).join('')}</dl>`;

/** Newest first: who did what, and when. */
export const history = entries => `<ol class="ab-history">${entries.map(([what, who, note]) =>
  `<li><b>${esc(what)}</b><p class="muted">${esc(who)}</p>${note ? `<p>${esc(note)}</p>` : ''}</li>`).join('')}</ol>`;

// ── list (app-list-table) ────────────────────────────────────────────────────

/**
 * columns: [{ label, num, sort }]; rows: arrays of HTML, the first cell being the row's name.
 * filters: [['All', 142, true], …].
 */
export function list({ title, noun, columns, rows = null, filters = [], search = '', searchValue = '', actions = [], total, state = null, level = 2 }) {
  const id = nextId('list');
  const sortable = rows ? columns.filter(c => c.sort) : [];
  const tools = filters.length || search || sortable.length ? `<div class="list__tools">
      ${filters.length ? `<div class="list__filters" role="group" aria-label="Filter ${esc(noun)}">${filters.map(([l, n, on]) =>
        `<button type="button" class="btn list__filter" aria-pressed="${!!on}">${esc(l)} · ${n}</button>`).join('')}</div>` : ''}
      ${search ? `<div class="list__search"><label class="form-field__label" for="${id}-q">Search ${esc(noun)}</label>
        <input class="field" id="${id}-q" type="search" placeholder="${esc(search)}" value="${esc(searchValue)}"></div>` : ''}
      ${sortable.length ? `<div class="list__sort-by"><label class="form-field__label" for="${id}-s">Sort by</label><select class="field" id="${id}-s">${sortable.flatMap(c => ['ascending', 'descending'].map(d =>
        `<option${c.sort === d ? ' selected' : ''}>${esc(c.label)}, ${d}</option>`)).join('')}</select></div>` : ''}
    </div>` : '';
  const table = rows ? `<div class="list__rows"><table class="data-table list__table" role="table" aria-labelledby="${id}">
      <thead role="rowgroup"><tr role="row">${columns.map(c => `<th scope="col" role="columnheader"${c.num ? ' class="num"' : ''}${c.sort ? ` aria-sort="${c.sort}"` : ''}>${c.sort
        ? `<button type="button" class="list__sort">${esc(c.label)}</button><span class="list__sort-label">${esc(c.label)}</span>${c.sort === 'none' ? '' : `<span aria-hidden="true"> ${c.sort === 'ascending' ? '↑' : '↓'}</span>`}` : esc(c.label)}</th>`).join('')}</tr></thead>
      <tbody role="rowgroup">${rows.map(r => `<tr role="row">${r.map((cell, i) => {
        const label = `<span class="list__cell-label" aria-hidden="true">${columns[i].label === 'Actions' ? '' : esc(columns[i].label)}</span>`;
        return i === 0 ? `<th scope="row" role="rowheader">${label}<span>${cell}</span></th>` : `<td role="cell"${columns[i].num ? ' class="num"' : ''}>${label}<span>${cell}</span></td>`;
      }).join('')}</tr>`).join('')}</tbody></table></div>
      ${paging(total ?? rows.length, rows.length)}` : '';
  return `<section class="card list" aria-labelledby="${id}">
    <div class="list__head"><h${level} class="section-title" id="${id}">${esc(title)}</h${level}><div class="list__actions">${actions.join('')}</div></div>
    ${tools}${state ?? table}</section>`;
}

function paging(total, shown) {
  const last = Math.ceil(total / 25);
  const pages = last > 1 ? `<nav aria-label="Pages"><ul class="ab-pages"><li>${button('Previous', { name: 'Previous page', disabled: true })}</li><li><button type="button" class="btn ab-pages__on" aria-label="Page 1" aria-current="page">1</button></li><li>${button('2', { name: 'Page 2' })}</li>${last > 3 ? '<li aria-hidden="true">…</li>' : ''}${last > 2 ? `<li>${button(String(last), { name: `Page ${last}` })}</li>` : ''}<li>${button('Next', { name: 'Next page' })}</li></ul></nav>` : '';
  return `<div class="ab-paging"><p>Showing 1–${total > 25 ? 25 : shown} of ${total}</p>${pages}</div>`;
}

// ── states (app-state-panel) ─────────────────────────────────────────────────

const panel = (kind, role, title, detail, actions = []) => `<div class="state-panel state-panel--${kind}"${role ? ` role="${role}"` : ''}>
    <p class="state-panel__title">${esc(title)}</p>${detail ? `<p class="state-panel__detail">${esc(detail)}</p>` : ''}
    ${actions.length ? `<div class="state-panel__actions">${actions.join('')}</div>` : ''}</div>`;

export const loading = noun => `<div class="state-panel" role="status"><span class="sr-only">Loading ${esc(noun)}…</span>
    <div class="state-panel__rows" aria-hidden="true"><span class="skeleton skeleton--mid"></span><span class="skeleton"></span><span class="skeleton"></span><span class="skeleton skeleton--short"></span></div></div>`;
export const loadError = noun => panel('error', 'alert', `Couldn't load ${noun}.`, 'Check your connection and try again.', [button('Try again')]);
export const empty = (title, detail = '', actions = []) => panel('empty', '', title, detail, actions);
export const noMatch = noun => panel('no-match', 'status', `No ${noun} match your search and filters.`, '', [button('Clear search and filters')]);
export const denied = (detail = 'If you think you should, ask the person who manages your community.') => panel('denied', 'alert', "You don't have access to this.", detail, [`<a class="btn" href="#">Go to my start page</a>`]);

// ── form (app-edit-form, app-form-field) ─────────────────────────────────────

/** type: text, email, tel, date, number, password, select, textarea, file. */
export function field(label, { value = '', type = 'text', optional = false, help = '', error = '', options = [], wide = false, placeholder = '' } = {}) {
  const id = nextId('f');
  const described = [help && `${id}-h`, error && `${id}-e`].filter(Boolean).join(' ');
  const attrs = `class="field" id="${id}"${described ? ` aria-describedby="${described}"` : ''}${error ? ' aria-invalid="true"' : ''}${optional ? '' : ' required'}`;
  const control = type === 'select' ? `<select ${attrs}>${options.map(o => `<option${o === value ? ' selected' : ''}>${esc(o)}</option>`).join('')}</select>`
    : type === 'textarea' ? `<textarea ${attrs} rows="4">${esc(value)}</textarea>`
      : `<input ${attrs} type="${type}" value="${type === 'file' ? '' : esc(value)}"${placeholder ? ` placeholder="${esc(placeholder)}"` : ''}>`;
  return `<div class="form-field${wide ? ' edit-form__wide' : ''}"><label class="form-field__label" for="${id}">${esc(label)}${optional ? ' <span class="form-field__optional">(optional)</span>' : ''}</label>
    ${control}${help ? `<p class="field-help" id="${id}-h">${esc(help)}</p>` : ''}${error ? `<p class="field-error" id="${id}-e">${esc(error)}</p>` : ''}</div>`;
}

export const choices = (legend, items, { type = 'radio', wide = true } = {}) => {
  const name = nextId('c');
  return `<fieldset class="dlg-fieldset${wide ? ' edit-form__wide' : ''}"><legend>${esc(legend)}</legend>${items.map(([label, on, help]) =>
    `<label class="dlg-radio"><input type="${type}" name="${name}"${on ? ' checked' : ''}><span>${esc(label)}${help ? `<br><span class="field-help">${esc(help)}</span>` : ''}</span></label>`).join('')}</fieldset>`;
};

export const form = ({ fields, submit, errors = [], refusal = '', cancel = 'Cancel', extra = [], saving = false }) => `<form class="edit-form" novalidate>
    ${errors.length ? `<div class="error-summary" role="alert"><p><b>${errors.length === 1 ? 'Fix 1 problem' : `Fix ${errors.length} problems`} to continue</b></p><ul>${errors.map(e => `<li><a href="#">${esc(e)}</a></li>`).join('')}</ul></div>` : ''}
    ${refusal ? alert(refusal) : ''}
    <div class="edit-form__grid">${fields.join('')}</div>
    <div class="edit-form__actions">${button(saving ? 'Saving…' : submit, { kind: 'primary', disabled: saving })}${extra.join('')}${cancel ? button(cancel, { kind: 'ghost' }) : ''}</div></form>`;

// ── confirmation (app-confirm-dialog) and import (app-file-import) ───────────

/** Drawn in the page rather than as an open modal, so that it shows next to the screen. */
export function dialog({ title, happens = [], unchanged = [], note = [], confirm, danger = false, body = '', refusal = '' }) {
  const id = nextId('dlg');
  const bullets = (h, items) => items.length ? `<div class="dlg-section"><h3>${h}</h3><ul>${items.map(i => `<li>${esc(i)}</li>`).join('')}</ul></div>` : '';
  return `<div class="ab-dialog" role="dialog" aria-labelledby="${id}"><h2 class="section-title" id="${id}" style="font-size:16px">${esc(title)}</h2>
    ${refusal ? `<div class="dlg-refusal">${alert(refusal)}</div>` : ''}${bullets('What happens', happens)}${bullets("What doesn't change", unchanged)}${bullets('Good to know', note)}
    ${body ? `<div class="dlg-form">${body}</div>` : ''}
    <div class="dlg-actions">${refusal ? button('Close') : button(confirm, { kind: danger ? 'danger' : 'primary' }) + button('Cancel')}</div></div>`;
}

export const importPick = ({ noun, busy = '' }) => `<div class="file-import">
    <p>Download the template, fill in one row for each ${esc(noun)}, then choose the file. Nothing is saved until you've seen a preview.</p>
    <p class="muted">In Excel or Google Sheets, save or download your spreadsheet as CSV.</p>
    <p>${link('Download the template (CSV)')}</p>
    <div class="file-import__pick">${busy ? `<p role="status">${esc(busy)}</p>` : `<label class="form-field__label" for="${'file-' + (uid + 1)}">CSV file</label><input type="file" id="${nextId('file')}" accept=".csv"><p class="field-help">A .csv file, up to 2 MB. You can also drop it here.</p>`}</div></div>`;

export const importReview = ({ file, summary, table, errors = false, save }) => `<div class="file-import">
    <p class="file-import__file"><b>${esc(file)}</b></p>
    ${alert(summary, errors ? 'error' : 'success')}<div class="file-import__scroll" tabindex="0" role="region" aria-label="${errors ? 'Problems in the file' : 'Preview of the file'}">${stackingTable(...table)}</div>
    <div class="edit-form__actions">${save ? button(save, { kind: 'primary' }) : ''}${button('Choose another file')}</div></div>`;

const stackingTable = (heads, rows) => `<table class="data-table list__table" role="table"><thead role="rowgroup"><tr role="row">${heads.map(h => `<th scope="col" role="columnheader">${esc(h)}</th>`).join('')}</tr></thead>
    <tbody role="rowgroup">${rows.map(r => `<tr role="row">${r.map((c, i) => i ? `<td role="cell"><span class="list__cell-label" aria-hidden="true">${esc(heads[i])}</span><span>${esc(c)}</span></td>` : `<th scope="row" role="rowheader">${esc(c)}</th>`).join('')}</tr>`).join('')}</tbody></table>`;

export const plainTable = (heads, rows) => `<table class="data-table"><thead><tr>${heads.map(h => `<th scope="col">${esc(h)}</th>`).join('')}</tr></thead>
    <tbody>${rows.map(r => `<tr>${r.map(c => `<td>${esc(c)}</td>`).join('')}</tr>`).join('')}</tbody></table>`;

// ── frames ───────────────────────────────────────────────────────────────────

const topBar = (area, initials) => `<header class="shell__top"><div class="shell__logo"><span class="logo-mark"></span><span class="hand" style="font-size:22px;font-weight:700">NekoHOA</span></div>
    <div class="shell__account" style="margin-left:auto;display:flex;align-items:center;gap:8px">
    ${area === 'company' ? button('Company', { name: 'Company area menu' }) : ''}
    <button type="button" class="avatar" aria-haspopup="menu" style="cursor:pointer;color:inherit">${initials ?? (area === 'resident' ? 'MO' : 'RV')}<span class="sr-only">, your account</span></button></div></header>`;

const strip = (area, place) => area === 'board'
  ? `<div class="ab-banner"><b>Board mode</b> · you are seeing association-wide data, not just your home</div><div class="shell__strip"><span class="pin-icon"></span><b>${esc(place)}</b></div>`
  : `<div class="shell__strip">${area === 'resident' ? '<span class="pin-icon"></span>' : ''}<b>${esc(place)}</b></div>`;

const PLACES = { resident: '12 Lantern Way · Willow Bend', board: 'Willow Bend', company: 'Company area' };

/** The settings page's own side list, inside the content (030). */
export const settings = (current, body, { title = 'Willow Bend', status = 'Active', crumbs = null, actions = [], intro = '' } = {}) => `${header(title, { crumbs, actions, intro })}
  <p>${pill(status, status === 'Active' ? 'ok' : '')}</p>
  <div class="ab-settings"><nav aria-label="Settings sections"><ul>${['Profile', 'Managers and memberships', 'Homes', 'Residents', 'Dues and late fees', 'Architectural review'].map(s =>
    `<li><a class="shell__side-item${s === current ? ' shell__side-item--active' : ''}" href="#"${s === current ? ' aria-current="page"' : ''}>${s}</a></li>`).join('')}</ul></nav><div class="ab-settings__body"><h2 class="section-title">${esc(current)}</h2>${body}</div></div>`;

const ARTBOARD_CSS = `
html,body{height:auto}
.shell{height:auto;overflow:visible}.shell__content{overflow:visible}
.ab-note{padding:10px 22px;font-size:12px;background:var(--ink);color:var(--paper)}
.ab-states{padding:22px;display:grid;gap:22px;background:var(--line-soft)}
.ab-state{background:var(--paper);border:1px solid var(--line);border-radius:12px;padding:14px;display:flex;flex-direction:column;gap:12px;min-width:0}
.ab-state>h2{font:500 11px 'Geist Mono',monospace;color:var(--ink-soft)}
.ab-banner{padding:9px 22px;background:var(--violet);border-bottom:1.5px solid var(--ink);font-size:12.5px}
.ab-cols{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(280px,100%),1fr));gap:14px;align-items:start}
.ab-facts{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:10px 16px}.ab-facts dt{font-size:12px;color:var(--ink-soft)}
.ab-history{list-style:none;display:grid;gap:12px}.ab-history li{border-left:3px solid var(--lav-2);padding-left:10px}
.ab-paging{display:flex;flex-wrap:wrap;gap:10px;align-items:center;padding:10px 16px;color:var(--ink-soft)}.ab-paging p{margin-right:auto}
.ab-pages{list-style:none;display:flex;gap:4px}.ab-pages .btn{min-height:36px}.ab-pages__on{background:var(--ink);color:var(--paper)}
.ab-state>.btn,.ab-auth .card>.btn{align-self:flex-start;justify-self:start}.ab-steps .muted{display:block}.ab-history .btn{margin-top:6px}.ab-pages li{align-self:center}
.ab-dialog{border:1.5px solid var(--ink);border-radius:16px;padding:20px;max-width:560px;background:var(--paper)}
.ab-settings{display:grid;grid-template-columns:190px minmax(0,1fr);gap:18px;align-items:start}.ab-settings ul{list-style:none}.ab-settings__body{display:grid;gap:14px;min-width:0}
.ab-auth .card p,.ab-facts dd{overflow-wrap:anywhere;min-width:0}.ab-auth .card,.ab-state>*{min-width:0}.ab-settings__body .edit-form__actions{margin-top:14px}.ab-tiles{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:12px}.ab-tiles b{display:block;font-size:24px}
.ab-auth{min-height:0;padding:40px 16px;align-items:center}.ab-auth .card{width:min(420px,100%);display:grid;gap:14px;padding:24px}
@media(max-width:767.98px){.ab-settings{grid-template-columns:minmax(0,1fr)}.ab-states{padding:14px}}
`;

/** screen: { file, title, area, role, nav, place, main, states: [[key, label, html]] } → a whole HTML document. */
export function page(screen, css) {
  const { title, area, role, nav, main, states = [] } = screen;
  const frame = area === 'public'
    ? `<main class="auth-page ab-auth" data-state="default">${main}</main>`
    : `<div class="shell">${topBar(area, screen.initials)}${strip(area, screen.place ?? PLACES[area])}<div class="shell__body">${sideNav(area, nav, role)}
      <main class="shell__content" data-state="default">${main}</main></div></div>`;
  return `<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>${esc(title)} · artboard</title>
<!-- Generated by "npm run artboards" (neko-hoa) from ../screens.mjs. Don't edit this file. -->
<style id="app-styles">${css}</style><style>${ARTBOARD_CSS}</style></head><body>
<p class="ab-note">Artboard · ${esc(title)} · seen by: ${esc(role)}</p>
${frame}
${states.length ? `<section class="ab-states" aria-label="Other states">${states.map(([key, label, html]) =>
    `<section class="ab-state" data-state="${key}" aria-label="${esc(label)}"><h2>${esc(label)}</h2>${html}</section>`).join('\n')}</section>` : ''}
${area === 'public' ? '' : `<script>document.querySelector('.shell__nav [aria-current]')?.scrollIntoView({ inline: 'center', block: 'nearest' });</script>`}
</body></html>
`.replace(/[ \t]+$/gm, '');
}

export const resetIds = () => { uid = 0; };
