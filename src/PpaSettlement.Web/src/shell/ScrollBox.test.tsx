import { Table, TableBody, TableCell, TableRow } from '@carbon/react';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, expect, test, vi } from 'vitest';
import { ScrollBox } from './ScrollBox';

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

/** Renders a table `tableWidth` pixels wide in a box `boxWidth` wide: the test's browser lays nothing out itself. */
function renderTable(tableWidth: number, boxWidth: number): { box: Element; content: HTMLElement } {
  vi.spyOn(Element.prototype, 'scrollWidth', 'get').mockReturnValue(tableWidth);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(boxWidth);
  const { container } = render(
    <>
      <h2 id="lines">Lines</h2>
      <ScrollBox labelledBy="lines">
        <Table aria-labelledby="lines">
          <TableBody>
            <TableRow>
              <TableCell>One</TableCell>
            </TableRow>
          </TableBody>
        </Table>
      </ScrollBox>
    </>,
  );
  return {
    box: container.querySelector('.scroll-box')!,
    content: container.querySelector<HTMLElement>('.cds--data-table-content')!,
  };
}

test('a table wider than its box is marked as cut until it is scrolled to its end', () => {
  const { box, content } = renderTable(700, 300);
  expect(box.classList.contains('scroll-box--cut')).toBe(true);

  content.scrollLeft = 400;
  fireEvent.scroll(content);
  expect(box.classList.contains('scroll-box--cut')).toBe(false);
});

test("a table wider than its box is a region a keyboard reaches, with the table's name", () => {
  const { content } = renderTable(700, 300);

  expect(screen.getByRole('region', { name: 'Lines' })).toBe(content);
  expect(content.tabIndex).toBe(0);
});

test('a table that fits is neither marked nor a stop for the keyboard, and a resize measures again', () => {
  const { box, content } = renderTable(300, 300);
  expect(box.classList.contains('scroll-box--cut')).toBe(false);
  expect(content.hasAttribute('tabindex')).toBe(false);
  expect(screen.queryByRole('region')).toBeNull();

  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(200);
  fireEvent(window, new Event('resize'));
  expect(box.classList.contains('scroll-box--cut')).toBe(true);
  expect(content.tabIndex).toBe(0);
});
