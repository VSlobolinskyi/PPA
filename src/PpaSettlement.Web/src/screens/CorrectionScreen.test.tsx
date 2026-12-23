import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import type { InvoiceItem } from '../api/invoices';
import { chooseLanguage } from '../i18n';
import { answer, renderAt, showTestText } from '../test/page';
import { customerId, firstInvoice, firstRun, line, listed, secondInvoice, secondRun } from '../test/seededPair';

const screenPath = `/t/tenant-a/customers/${customerId}/correction`;
const monthPath = `/t/tenant-a/customers/${customerId}/invoices?month=2026-11`;
const invoicePath = ({ id }: { id: string }) => `/t/tenant-a/invoices/${id}`;
const runPath = ({ id }: { id: string }) => `/t/tenant-a/runs/${id}`;

const fetchMock = vi.fn<typeof fetch>();
/** What each path answers; a path not listed never answers. */
let answers: Map<string, () => Response>;

beforeEach(async () => {
  answers = new Map();
  fetchMock.mockImplementation((input) => {
    const reply = answers.get(String(input));
    return reply ? Promise.resolve(reply()) : new Promise<Response>(() => {});
  });
  vi.stubGlobal('fetch', fetchMock);
  await showTestText();
  answerPair();
});

afterEach(() => {
  cleanup();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

/** The API answers the month with these two invoices and their runs: the seed's, unless told otherwise. */
function answerPair(before: InvoiceItem = firstInvoice, after: InvoiceItem = secondInvoice, more: InvoiceItem[] = []): void {
  answers.set(monthPath, () => answer(200, [...more, before, after].map(listed)));
  answers.set(invoicePath(before), () => answer(200, before));
  answers.set(invoicePath(after), () => answer(200, after));
  answers.set(runPath(firstRun), () => answer(200, firstRun));
  answers.set(runPath(secondRun), () => answer(200, secondRun));
}

function requests(): string[] {
  return fetchMock.mock.calls.map(([input]) => String(input));
}

/** Shows the screen and waits for the comparison. */
async function showComparison(): Promise<void> {
  renderAt(`${screenPath}?month=2026-11`);
  await screen.findByText('correction.difference');
}

/** Lets pending answers settle, on the real clock or a fake one. */
async function settle(ms = 0): Promise<void> {
  await act(async () => {
    if (vi.isFakeTimers()) {
      await vi.advanceTimersByTimeAsync(ms);
    } else {
      await new Promise((resolve) => setTimeout(resolve, ms));
    }
  });
}

function rows(): HTMLElement[] {
  return within(screen.getByRole('table', { name: 'correction.title' })).getAllByRole('row').slice(1);
}

const textsOf = (row: HTMLElement) => [...row.children].map((cell) => cell.textContent);
const isMarked = (row: HTMLElement) => row.classList.contains('correction__changed');

describe("the seed's correction", () => {
  test('reads the month, then both invoices and both runs: five requests', async () => {
    await showComparison();

    expect(requests()[0]).toBe(monthPath);
    expect(requests().slice(1).sort()).toEqual(
      [invoicePath(firstInvoice), invoicePath(secondInvoice), runPath(firstRun), runPath(secondRun)].sort(),
    );
  });

  test('says what happened, with both totals and their difference', async () => {
    await showComparison();

    expect(screen.getByRole('heading', { level: 1, name: 'correction.title' })).toBeTruthy();
    expect(screen.getByText('correction.solarFell site.name 2 0.250 kWh')).toBeTruthy();
    expect(screen.queryByText('correction.general')).toBeNull();
    const [before, after] = [...document.querySelectorAll('.correction__invoice')];
    expect(before?.textContent).toBe('tenant-a-202611-C01-1¥50,911invoiceStatus.superseded');
    expect(before?.querySelector('s')?.textContent).toBe('¥50,911');
    expect(after?.textContent).toBe('tenant-a-202611-C01-2¥50,905invoiceStatus.current');
    expect(screen.getByText('correction.difference').nextElementSibling?.textContent).toBe('\u2212¥6');
    expect(screen.getByText('correction.breakdown ¥5 ¥1')).toBeTruthy();
  });

  test('sets the lines side by side, then the tax and the total; only the two changed rows are marked', async () => {
    await showComparison();

    expect(rows().map(textsOf)).toEqual([
      ['site.name 1', 'line.solar', '295.730', '¥5,441', '295.730', '¥5,441', '–'],
      ['site.name 1', 'line.topUp', '359.470', '¥8,932', '359.470', '¥8,932', '–'],
      ['site.name 2', 'line.solar', '490.073', '¥9,017', '489.823', '¥9,012', '\u2212¥5'],
      ['site.name 2', 'line.topUp', '597.127', '¥14,838', '597.127', '¥14,838', '–'],
      ['site.name 3', 'line.solar', '165.785', '¥3,050', '165.785', '¥3,050', '–'],
      ['site.name 3', 'line.topUp', '201.415', '¥5,005', '201.415', '¥5,005', '–'],
      ['correction.tax', '¥4,628', '', '¥4,627', '\u2212¥1'],
      ['column.total', '¥50,911', '', '¥50,905', '\u2212¥6'],
    ]);
    expect(rows().map(isMarked)).toEqual([false, false, true, false, false, false, true, false]);
  });

  test('leads back to the month, and on to both invoices and the settlement', async () => {
    await showComparison();

    const link = (name: string) => screen.getByRole('link', { name }).getAttribute('href');
    expect(link('Sample Buyer A (synthetic) · November 2026')).toBe(monthPath);
    expect(link('tenant-a-202611-C01-1')).toBe(invoicePath(firstInvoice));
    expect(link('tenant-a-202611-C01-2')).toBe(invoicePath(secondInvoice));
    expect(link('correction.openCurrent')).toBe(invoicePath(secondInvoice));
    expect(link('correction.openFirst')).toBe(invoicePath(firstInvoice));
    expect(link('correction.seeSettlement')).toBe(runPath(secondRun));
  });

  test('its figures follow the language, with no new request', async () => {
    await showComparison();
    await act(() => chooseLanguage('ja'));

    expect(screen.getByText('correction.difference (ja)').nextElementSibling?.textContent).toBe('\u2212￥6');
    expect(requests()).toHaveLength(5);
    await act(() => chooseLanguage('en'));
  });

  test('without a month in the address it is the opening month’s', async () => {
    renderAt(screenPath);
    expect(await screen.findByText('correction.difference')).toBeTruthy();
  });
});

describe('any other change', () => {
  test('a top-up line that changed alone gets the general sentence', async () => {
    const lines = firstInvoice.lines.map((of) => (of.energyWh === 597127 ? line('S02', 'TopUp', 596877, 14832) : of));
    answerPair(firstInvoice, { ...secondInvoice, lines });
    await showComparison();

    expect(screen.getByText('correction.general')).toBeTruthy();
    expect(rows().map(isMarked)).toEqual([false, false, false, true, false, false, true, false]);
  });

  test('a surplus that moved alone says the lines are the same, marks none, and differs by a plain ¥0', async () => {
    const { lines, taxLines, totalYen } = firstInvoice;
    answerPair(firstInvoice, { ...secondInvoice, lines, taxLines, totalYen });
    await showComparison();

    expect(screen.getByText('correction.noLines')).toBeTruthy();
    expect(screen.queryByText('correction.general')).toBeNull();
    expect(rows().some(isMarked)).toBe(false);
    expect(rows().map((row) => row.lastElementChild?.textContent)).toEqual([...Array<string>(7).fill('–'), '¥0']);
    expect(screen.getByText('correction.difference').nextElementSibling?.textContent).toBe('¥0');
    expect(screen.getByText('correction.breakdown ¥0 ¥0')).toBeTruthy();
  });

  test('a line on one side only shows dashes on the other', async () => {
    answerPair(firstInvoice, { ...secondInvoice, lines: [...firstInvoice.lines.slice(1), line('M-7', 'Ppa', 1000, 18)] });
    await showComparison();

    expect(textsOf(rows()[0]!)).toEqual(['M-7', 'line.solar', '–', '–', '1.000', '¥18', '+¥18']);
    expect(textsOf(rows()[1]!)).toEqual(['site.name 1', 'line.solar', '295.730', '¥5,441', '–', '–', '\u2212¥5,441']);
    expect(rows().slice(0, 3).map(isMarked)).toEqual([true, true, false]);
  });

  test('an energy that moved by less than a yen is marked, its change ¥0', async () => {
    const lines = firstInvoice.lines.map((of) => (of.energyWh === 490073 ? line('S02', 'Ppa', 490072, 9017) : of));
    answerPair(firstInvoice, { ...secondInvoice, lines, taxLines: firstInvoice.taxLines, totalYen: 50911 });
    await showComparison();

    expect(textsOf(rows()[2]!)[6]).toBe('¥0');
    expect(rows().map(isMarked)).toEqual([false, false, true, false, false, false, false, false]);
    expect(textsOf(rows()[6]!)[4]).toBe('–');
  });

  test('energy and tax that moved opposite ways have their signs', async () => {
    const taxLines = [{ taxRatePercent: 10, taxableAmountYen: 46278, taxYen: 4630 }];
    answerPair(firstInvoice, { ...secondInvoice, taxLines, totalYen: 50908 });
    await showComparison();

    expect(screen.getByText('correction.breakdown \u2212¥5 +¥2')).toBeTruthy();
  });

  test('in a longer chain the last two are compared, and no button says "the first"', async () => {
    const oldest: InvoiceItem = { ...firstInvoice, id: 'aaaaaaaa-5892-4989-9fe7-6b18b1856921', number: 'oldest' };
    answerPair({ ...firstInvoice, correctsInvoiceId: oldest.id }, secondInvoice, [oldest]);
    await showComparison();

    expect(screen.getByText('correction.general')).toBeTruthy();
    expect(screen.queryByRole('link', { name: 'correction.openFirst' })).toBeNull();
    expect(screen.getByRole('link', { name: 'tenant-a-202611-C01-1' })).toBeTruthy();
    expect(requests()).toHaveLength(5);
  });
});

describe('a month with no correction', () => {
  test.each<[string, InvoiceItem[]]>([
    ['one invoice', [{ ...firstInvoice, status: 'issued' }]],
    ['a correction still a draft', [{ ...firstInvoice, status: 'issued' }, { ...secondInvoice, status: 'draft', issueDate: null }]],
    ['no invoice', []],
  ])('with %s, says so after one request, and links back', async (_, invoices) => {
    answers.set(monthPath, () => answer(200, invoices.map(listed)));
    renderAt(`${screenPath}?month=2026-11`);

    expect(await screen.findByRole('heading', { level: 1, name: 'correction.none.title' })).toBeTruthy();
    expect(screen.getByText('correction.none.body November 2026')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'run.back November 2026' }).getAttribute('href')).toBe(monthPath);
    expect(screen.queryByRole('table')).toBeNull();
    expect(requests()).toEqual([monthPath]);
  });
});

describe('until every read has answered, and when one cannot', () => {
  const reads: [string, string][] = [
    ['the month', monthPath],
    ['the first invoice', invoicePath(firstInvoice)],
    ['the correction', invoicePath(secondInvoice)],
    ["the first invoice's run", runPath(firstRun)],
    ["the correction's run", runPath(secondRun)],
  ];

  /** No part of a comparison is on the screen. */
  function expectNoComparison(): void {
    expect(screen.queryByRole('table', { name: 'correction.title' })).toBeNull();
    expect(screen.queryByText('correction.difference')).toBeNull();
    expect(screen.queryByText(/¥/)).toBeNull();
  }

  test.each(reads)('%s still pending: the title and the wait, nothing of the comparison', async (_, path) => {
    answers.delete(path);
    renderAt(`${screenPath}?month=2026-11`);
    await settle();

    expect(screen.getByRole('heading', { level: 1, name: 'correction.title' })).toBeTruthy();
    expect(screen.getByText('state.loading')).toBeTruthy();
    expectNoComparison();
  });

  test.each(reads)('%s not found: not found alone', async (_, path) => {
    answers.set(path, () => answer(404));
    renderAt(`${screenPath}?month=2026-11`);

    expect(await screen.findByRole('heading', { level: 1, name: 'notFound.title' })).toBeTruthy();
    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1);
    expectNoComparison();
  });

  test.each(reads)('%s failed: one error, whose retry sends that read alone', async (_, path) => {
    const good = answers.get(path)!;
    answers.set(path, () => answer(500));
    renderAt(`${screenPath}?month=2026-11`);
    expect(await screen.findAllByRole('alert')).toHaveLength(1);
    expectNoComparison();

    answers.set(path, good);
    fetchMock.mockClear();
    fireEvent.click(screen.getByRole('button', { name: 'state.error.retry' }));

    expect(await screen.findByText('correction.difference')).toBeTruthy();
    expect(requests().filter((sent) => sent === path)).toHaveLength(1);
    // The month's retry is followed by the four reads it names; the others' by nothing.
    expect(requests()).toHaveLength(path === monthPath ? 5 : 1);
  });

  test.each(
    reads.flatMap(([name, path]) => [
      [name, path, 503, 30, 'state.waking.title'] as const,
      [name, path, 429, 60, 'state.limited.title'] as const,
    ]),
  )('%s, %s, answering %i waits its %i seconds, then shows the comparison', async (_, path, status, seconds, title) => {
    vi.useFakeTimers();
    const good = answers.get(path)!;
    answers.set(path, () => answer(status, undefined, { 'Retry-After': String(seconds) }));
    renderAt(`${screenPath}?month=2026-11`);
    await settle();

    expect(screen.getByText(title)).toBeTruthy();
    expect(screen.queryByRole('alert')).toBeNull();
    expectNoComparison();

    answers.set(path, good);
    await settle(seconds * 1000);
    expect(screen.getByText('correction.difference')).toBeTruthy();
    expect(requests()).toHaveLength(6);
  });

  test('the header is the same element from the first read to the last', async () => {
    renderAt(`${screenPath}?month=2026-11`);
    const [header, crumb] = [screen.getByRole('banner'), screen.getByRole('link', { name: 'retailer.a' })];
    await screen.findByText('correction.difference');

    expect(screen.getByRole('banner')).toBe(header);
    expect(screen.getByRole('link', { name: 'retailer.a' })).toBe(crumb);
  });

  test.each([
    ['a list that lacks the invoice corrected', monthPath, () => [listed(secondInvoice)]],
    ['an invoice of another shape', invoicePath(firstInvoice), () => ({ ...firstInvoice, lines: null })],
    ['a run of another shape', runPath(secondRun), () => ({ ...secondRun, surplusWh: undefined })],
  ])('%s is an error', async (_, path, body) => {
    answers.set(path, () => answer(200, body()));
    renderAt(`${screenPath}?month=2026-11`);

    expect(await screen.findByRole('alert')).toBeTruthy();
    expectNoComparison();
  });

  test.each([`${screenPath}?month=2026-13`, '/t/tenant-a/customers/C01/correction', `/t/no%20such/customers/${customerId}/correction`])(
    'an address that can name nothing, %s, is not found, with no request',
    async (path) => {
      renderAt(path);
      await settle();

      expect(screen.getByRole('heading', { level: 1, name: 'notFound.title' })).toBeTruthy();
      expect(fetchMock).not.toHaveBeenCalled();
    },
  );
});
