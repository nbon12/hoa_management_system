// 033/035: a small Markdown renderer for converted document pages and chat answers. It covers what
// those contain (headings, paragraphs, lists, tables, bold, italic, code) and nothing else: links and
// images show as their text, and all HTML in the source is escaped, so the text can only ever be text.
// The result still goes through Angular's sanitizer at the [innerHTML] binding.

const ESCAPES: Record<string, string> = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' };

function escapeHtml(text: string): string {
  return text.replace(/[&<>"']/g, c => ESCAPES[c]);
}

/** `[D12 p.3]`, also `[D12 p.3-4]` and `[D12 p.3, D4 p.1]`: what the tools ask the model to write. */
const CITATION_GROUP = /\[(D\d+ p\.\s?\d+(?:\s?[-–]\s?\d+)?(?:\s?[,;]\s?D\d+ p\.\s?\d+(?:\s?[-–]\s?\d+)?)*)\]/g;
const CITATION = /D(\d+) p\.\s?(\d+)(?:\s?[-–]\s?\d+)?/g;

function inline(source: string, citations: boolean): string {
  const codes: string[] = [];
  let text = escapeHtml(source)
    .replace(/`([^`]+)`/g, (_, code: string) => `\u0000${codes.push(code) - 1}\u0000`)
    .replace(/!?\[([^\]]*)\]\((?:[^()\s]|\([^()]*\))*(?:\s[^)]*)?\)/g, '$1')
    .replace(/\*\*(\S(?:.*?\S)?)\*\*/g, '<strong>$1</strong>')
    .replace(/__(\S(?:.*?\S)?)__(?!\w)/g, '<strong>$1</strong>')
    .replace(/(^|[^*\w])\*(\S(?:[^*]*?\S)?)\*(?![*\w])/g, '$1<em>$2</em>')
    .replace(/(^|[^_\w])_(\S(?:[^_]*?\S)?)_(?![_\w])/g, '$1<em>$2</em>');
  if (citations) {
    text = text.replace(CITATION_GROUP, (_, group: string) => group.replace(CITATION,
      (cite: string, doc: string, page: string) =>
        `<a class="cite" href="#cite-D${doc}-${page}" aria-label="Open document D${doc} at page ${page}">${cite}</a>`));
  }
  return text.replace(/\u0000(\d+)\u0000/g, (_, i: string) => `<code>${codes[+i]}</code>`);
}

const HEADING = /^(#{1,6})\s+(.*?)\s*#*$/;
const BULLET = /^(\s*)(?:[-*+•])\s+(.*)$/;
const NUMBER = /^(\s*)(\d{1,4})[.)]\s+(.*)$/;
const TABLE_RULE = /^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?\s*$/;

function cells(line: string): string[] {
  return line.trim().replace(/^\|/, '').replace(/\|$/, '').split(/(?<!\\)\|/).map(c => c.trim().replace(/\\\|/g, '|'));
}

/**
 * Markdown to HTML. Headings start two levels down, because the page around the text already has its
 * own `h1` and `h2`. With `citations`, `[D12 p.3]` becomes a link the host handles (`citationOf`).
 */
export function renderMarkdown(source: string, opts: { citations?: boolean } = {}): string {
  const citations = opts.citations ?? false;
  const lines = (source ?? '').replace(/\r\n?/g, '\n').replace(/\u0000/g, '').split('\n');
  const out: string[] = [];
  let paragraph: string[] = [];
  const flush = () => {
    if (paragraph.length) out.push(`<p>${paragraph.map(l => inline(l, citations)).join('<br>')}</p>`);
    paragraph = [];
  };

  for (let i = 0; i < lines.length; i++) {
    const line = lines[i];
    if (!line.trim()) { flush(); continue; }
    if (/^\s*<!--.*-->\s*$/.test(line)) continue;

    const heading = HEADING.exec(line);
    if (heading) {
      flush();
      const level = Math.min(6, heading[1].length + 2);
      out.push(`<h${level}>${inline(heading[2], citations)}</h${level}>`);
      continue;
    }
    if (/^\s*([-*_])(?:\s*\1){2,}\s*$/.test(line)) { flush(); out.push('<hr>'); continue; }

    if (line.includes('|') && i + 1 < lines.length && TABLE_RULE.test(lines[i + 1]) && lines[i + 1].includes('-')) {
      flush();
      const head = cells(line);
      const rows: string[][] = [];
      i += 2;
      while (i < lines.length && lines[i].includes('|') && lines[i].trim()) rows.push(cells(lines[i++]));
      i--;
      out.push(`<div class="md-table"><table><thead><tr>${head.map(c => `<th scope="col">${inline(c, citations)}</th>`).join('')}</tr></thead><tbody>${
        rows.map(r => `<tr>${head.map((_, n) => `<td>${inline(r[n] ?? '', citations)}</td>`).join('')}</tr>`).join('')}</tbody></table></div>`);
      continue;
    }

    if (BULLET.test(line) || NUMBER.test(line)) {
      flush();
      const block: string[] = [];
      while (i < lines.length && lines[i].trim() && (BULLET.test(lines[i]) || NUMBER.test(lines[i]) || /^\s{2,}\S/.test(lines[i]))) block.push(lines[i++]);
      i--;
      out.push(list(block, citations));
      continue;
    }
    paragraph.push(line.trim());
  }
  flush();
  return out.join('\n');
}

/** One list, with deeper-indented items nested. Continuation lines join the item above. */
function list(block: string[], citations: boolean): string {
  interface Item { text: string; children: string[] }
  const first = BULLET.exec(block[0]) ?? NUMBER.exec(block[0])!;
  const indent = first[1].length;
  const ordered = !BULLET.test(block[0]);
  const items: Item[] = [];
  for (const line of block) {
    const match = BULLET.exec(line) ?? NUMBER.exec(line);
    if (match && match[1].length <= indent) items.push({ text: match[match.length - 1], children: [] });
    else if (match) items[items.length - 1].children.push(line);
    else if (items[items.length - 1].children.length) items[items.length - 1].children.push(line);
    else items[items.length - 1].text += ` ${line.trim()}`;
  }
  const start = ordered && +first[2] !== 1 ? ` start="${+first[2]}"` : '';
  const tag = ordered ? 'ol' : 'ul';
  return `<${tag}${start}>${items.map(i => `<li>${inline(i.text, citations)}${i.children.length ? list(i.children, citations) : ''}</li>`).join('')}</${tag}>`;
}

export interface Citation {
  reference: string;
  page: number;
}

/** The citation a click landed on, if any. */
export function citationOf(event: Event): Citation | null {
  const link = (event.target as HTMLElement | null)?.closest?.('a.cite');
  const match = /#cite-(D\d+)-(\d+)$/.exec(link?.getAttribute('href') ?? '');
  return match ? { reference: match[1], page: +match[2] } : null;
}
