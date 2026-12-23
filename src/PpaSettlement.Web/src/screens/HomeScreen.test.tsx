import { cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import file from '../demo/demo-month.json';
import { currentPath, renderAt, showPayloads, showTestText } from '../test/page';

const fetchMock = vi.fn<typeof fetch>();

beforeEach(async () => {
  vi.stubGlobal('fetch', fetchMock);
  fetchMock.mockReturnValue(new Promise<Response>(() => {}));
  await showTestText();
});

afterEach(() => {
  cleanup();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
});

const main = () => within(screen.getByRole('main'));

describe('Home', () => {
  test('says what the service does, leads on from there, and reads no data', () => {
    renderAt('/');

    expect(main().getByRole('heading', { level: 1, name: 'home.title' })).toBeTruthy();
    expect(main().getAllByRole('heading', { level: 2 }).map((heading) => heading.textContent)).toEqual([
      'home.chart.title',
      'home.path.title',
      'home.why.title',
      'home.retailers.title',
    ]);
    expect(main().getAllByRole('link').map((link) => link.getAttribute('href'))).toEqual([
      '/t/tenant-a/customers',
      '/how-it-works',
      '/t/tenant-a/customers',
      '/t/tenant-b/customers',
    ]);
    expect(main().getByRole('slider', { name: 'home.chart.label' })).toBeTruthy();
    expect(main().getByText('home.chart.subtitle November 15, 2026')).toBeTruthy();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  test("its figures are the file's: the month's half-hours, and a reading of each for the plant and every site", () => {
    renderAt('/');

    const { sites, invoice } = file['tenant-a'];
    const count = (value: number) => value.toLocaleString('en');
    expect(main().getByText('home.figures.halfHours').previousSibling?.textContent).toBe(count(file.halfHours.length));
    expect(main().getByText('home.figures.readings').previousSibling?.textContent).toBe(
      count(file.halfHours.length * (sites.length + 1)),
    );

    const taxByLine = invoice.lines.reduce(
      (tax, { amountYen }) => tax + Math.floor((amountYen * invoice.taxRatePercent) / 100),
      0,
    );
    expect(main().getByText(`home.why.errors.body ¥${invoice.taxYen - taxByLine}`)).toBeTruthy();
  });

  test('names each retailer in the link to its data, and opens it with no reload', () => {
    renderAt('/');
    expect(main().getByRole('link', { name: 'home.retailers.open retailer.a' })).toBeTruthy();

    const notPrevented = fireEvent.click(main().getByRole('link', { name: 'home.retailers.open retailer.b' }));

    expect(notPrevented).toBe(false);
    expect(currentPath()).toBe('/t/tenant-b/customers');
    expect(screen.getByRole('heading', { level: 1, name: 'customers.title' })).toBeTruthy();
  });

  test.each(['en', 'ja'] as const)('fills every value its texts take, in %s', async (language) => {
    await showPayloads(language);
    renderAt('/');

    expect(screen.getByRole('main').textContent).not.toMatch(/\{\{|undefined|NaN/);
  });
});
