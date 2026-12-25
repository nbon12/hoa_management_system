import { render, screen, fireEvent } from '@testing-library/angular';
import { renderMarkdown } from './markdown';
import { MarkdownComponent } from './markdown.component';

describe('renderMarkdown (033)', () => {
  const cases: [string, string, string][] = [
    ['headings start at h3', '# Title\n### Deep', '<h3>Title</h3>\n<h5>Deep</h5>'],
    ['a paragraph keeps its line breaks', 'one\ntwo\n\nthree', '<p>one<br>two</p>\n<p>three</p>'],
    ['bold, italic and code', '**b** *i* `a*b*`', '<p><strong>b</strong> <em>i</em> <code>a*b*</code></p>'],
    ['underscores inside words stay', 'a_b_c and 2*3*4', '<p>a_b_c and 2*3*4</p>'],
    ['bullets', '- a\n- b', '<ul><li>a</li><li>b</li></ul>'],
    ['nested bullets', '- a\n  - b\n- c', '<ul><li>a<ul><li>b</li></ul></li><li>c</li></ul>'],
    ['a list keeps its first number', '3. c\n4. d', '<ol start="3"><li>c</li><li>d</li></ol>'],
    ['a wrapped item', '- a\n  more', '<ul><li>a more</li></ul>'],
    ['a rule', 'a\n\n---', '<p>a</p>\n<hr>'],
    ['page markers are dropped', '<!-- page 3 -->\ntext', '<p>text</p>'],
    ['links show their text only', '[site](https://x.test/a_(b)) ![pic](p.png)', '<p>site pic</p>'],
  ];
  for (const [name, source, html] of cases)
    it(name, () => expect(renderMarkdown(source)).toBe(html));

  it('renders a table, padding short rows', () => {
    expect(renderMarkdown('| Item | Cost |\n|---|---:|\n| Lawn | $5 |\n| Snow |')).toBe(
      '<div class="md-table"><table><thead><tr><th scope="col">Item</th><th scope="col">Cost</th></tr></thead>'
      + '<tbody><tr><td>Lawn</td><td>$5</td></tr><tr><td>Snow</td><td></td></tr></tbody></table></div>');
  });

  it('never lets HTML in the text through', () => {
    for (const evil of ['<img src=x onerror=alert(1)>', '**<script>x</script>**', '| <b>a</b> |\n|---|\n| `<i>` |', '[<a href=javascript:x>](javascript:alert(1))']) {
      const box = document.createElement('div');
      box.innerHTML = renderMarkdown(evil, { citations: true });
      expect(box.querySelector('img, script, i, a')).withContext(evil).toBeNull();
    }
  });

  it('turns citations into links only when asked, several in one bracket too', () => {
    expect(renderMarkdown('See [D12 p.3].')).toBe('<p>See [D12 p.3].</p>');
    const box = document.createElement('div');
    box.innerHTML = renderMarkdown('Fences [D12 p.3-4, D7 p.1] and [D3 p. 9].', { citations: true });
    expect(Array.from(box.querySelectorAll('a.cite')).map(a => a.getAttribute('href'))).toEqual(['#cite-D12-3', '#cite-D7-1', '#cite-D3-9']);
    expect(box.textContent).toBe('Fences D12 p.3-4, D7 p.1 and D3 p. 9.');
  });

  it('emits the citation that was clicked', async () => {
    const cite = jasmine.createSpy('cite');
    await render(MarkdownComponent, { inputs: { text: 'No fences [D12 p.3].', citations: true }, on: { cite } });
    fireEvent.click(screen.getByText('No fences', { exact: false }));
    expect(cite).not.toHaveBeenCalled();
    const click = new MouseEvent('click', { bubbles: true, cancelable: true });
    screen.getByRole('link', { name: 'Open document D12 at page 3' }).dispatchEvent(click);
    expect(cite).toHaveBeenCalledOnceWith({ reference: 'D12', page: 3 });
    expect(click.defaultPrevented).toBeTrue();
  });
});
