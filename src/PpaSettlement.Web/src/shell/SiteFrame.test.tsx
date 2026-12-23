import { cleanup, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import { MemoryRouter } from 'react-router';
import { renderAt, showTestText } from '../test/page';
import { SiteHeader } from './SiteHeader';

const pages = [
  ['shell.nav.home', '/'],
  ['shell.nav.features', '/features'],
  ['shell.nav.how', '/how-it-works'],
  ['shell.nav.about', '/about'],
];

beforeEach(async () => {
  vi.stubGlobal('fetch', vi.fn(() => new Promise<Response>(() => {})));
  await showTestText();
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const banner = () => within(screen.getByRole('banner'));
const pageLinks = (nav: HTMLElement) =>
  within(nav).getAllByRole('link').map((link) => [link.textContent, link.getAttribute('href')]);
/** The links marked as the page being read. */
const marked = (nav: HTMLElement) =>
  within(nav).getAllByRole('link').filter((link) => link.getAttribute('aria-current') === 'page').map((link) => link.textContent);

describe('the header', () => {
  const nav = () => screen.getByRole('navigation', { name: 'shell.nav.label' });

  test('leads to the four pages and into the demo', () => {
    renderAt('/');

    expect(pageLinks(nav())).toEqual(pages);
    expect(banner().getByRole('link', { name: 'shell.openDemo' }).getAttribute('href')).toBe('/t/tenant-a/customers');
  });

  test.each(pages)('marks %s, at %s, as the page being read, and no other', (name, path) => {
    renderAt(path!);

    expect(marked(nav())).toEqual([name]);
  });

  test("marks no page on the demo's screens", () => {
    renderAt('/t/tenant-a/customers');

    expect(marked(nav())).toEqual([]);
  });
});

describe('the menu', () => {
  const button = (name: 'shell.menu.open' | 'shell.menu.close') => screen.getByRole('button', { name });
  const closed = () => screen.queryByRole('button', { name: 'shell.menu.close' }) === null;
  /** The menu's own list of pages: the header's comes first, which its styles hide where the menu shows. */
  const menuNav = () => screen.getAllByRole('navigation', { name: 'shell.nav.label' })[1]!;

  async function openAt(path: string): Promise<void> {
    renderAt(path);
    await userEvent.click(button('shell.menu.open'));
  }

  test('opens to the same pages, the one being read marked, the theme switch and the demo', async () => {
    renderAt('/about');
    expect(button('shell.menu.open').getAttribute('aria-expanded')).toBe('false');
    expect(screen.getAllByRole('navigation')).toHaveLength(1);

    await userEvent.click(button('shell.menu.open'));

    expect(button('shell.menu.close').getAttribute('aria-expanded')).toBe('true');
    expect(pageLinks(menuNav())).toEqual(pages);
    expect(marked(menuNav())).toEqual(['shell.nav.about']);
    expect(screen.getAllByRole('button', { name: 'shell.theme.toDark' })).toHaveLength(2);
    expect(screen.getAllByRole('link', { name: 'shell.openDemo' })).toHaveLength(2);
  });

  test('the next stop of the keyboard after its button is its first page', async () => {
    await openAt('/');
    expect(document.activeElement).toBe(button('shell.menu.close'));

    await userEvent.tab();

    expect(document.activeElement).toBe(within(menuNav()).getByRole('link', { name: 'shell.nav.home' }));
  });

  test('Escape closes it and gives the focus back to its button', async () => {
    await openAt('/');
    await userEvent.tab();

    await userEvent.keyboard('{Escape}');

    expect(closed()).toBe(true);
    expect(screen.getAllByRole('navigation')).toHaveLength(1);
    expect(document.activeElement).toBe(button('shell.menu.open'));
  });

  test('a second press of its button closes it', async () => {
    await openAt('/');
    await userEvent.click(button('shell.menu.close'));

    expect(closed()).toBe(true);
  });

  test('a followed link closes it, where the header stays on screen too', async () => {
    // The header with no screen under it, so it is the same header before and after, whichever pages have screens.
    render(
      <MemoryRouter initialEntries={['/features']}>
        <SiteHeader />
      </MemoryRouter>,
    );
    await userEvent.click(button('shell.menu.open'));

    await userEvent.click(within(menuNav()).getByRole('link', { name: 'shell.nav.about' }));

    expect(marked(screen.getByRole('navigation', { name: 'shell.nav.label' }))).toEqual(['shell.nav.about']);
    expect(closed()).toBe(true);
    expect(document.activeElement).toBe(button('shell.menu.open'));
  });

  test('a press elsewhere closes it and leaves the focus alone', async () => {
    await openAt('/');
    await userEvent.click(screen.getByRole('main'));

    expect(closed()).toBe(true);
    expect(document.activeElement).not.toBe(button('shell.menu.open'));
  });

  test('the focus moving on past its end closes it', async () => {
    await openAt('/');
    const last = screen.getAllByRole('link', { name: 'shell.openDemo' })[1]!;
    last.focus();
    expect(closed()).toBe(false);

    await userEvent.tab();

    expect(screen.getByRole('main').contains(document.activeElement)).toBe(true);
    expect(closed()).toBe(true);
  });
});

describe('the footer', () => {
  test('says who made the site and that its data is invented, on every screen', () => {
    for (const path of ['/', '/no-such-page', '/t/tenant-a/customers']) {
      renderAt(path);
      const footer = within(screen.getByRole('contentinfo'));
      expect(footer.getByText('shell.footer.madeBy Vitalii Slobolinskyi')).toBeTruthy();
      expect(footer.getByText('shell.footer.note')).toBeTruthy();
      cleanup();
    }
  });

  test('links out in a new tab, says so, and gives the other page no hold on this one', () => {
    renderAt('/');

    const links = within(screen.getByRole('contentinfo')).getAllByRole('link');
    expect(links.map((link) => link.getAttribute('href'))).toEqual([
      'https://slobolinskyi.vercel.app',
      'https://github.com/VSlobolinskyi/PPA',
      'https://github.com/VSlobolinskyi/PPA/blob/main/SPEC.md',
    ]);
    for (const [index, name] of ['portfolio', 'code', 'specification'].entries()) {
      const link = screen.getByRole('link', { name: `shell.links.${name} shell.newTab` });
      expect(link).toBe(links[index]);
      expect(link.getAttribute('target')).toBe('_blank');
      expect(link.getAttribute('rel')).toBe('noopener noreferrer');
    }
  });
});
