import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import type { CustomerItem } from '../api/customers';
import type { CustomerInvoiceItem } from '../api/invoices';
import { chooseLanguage } from '../i18n';
import { answer, currentPath, currentSearch, renderAt, showTestText } from '../test/page';

const customerId = '6f1d1c52-0d36-4c1e-9a43-1b2a3c4d5e60';
const firstId = 'cf125448-cf6b-4a5e-9c1f-f2fe2372f9fe';
const secondId = 'd990109f-5892-4989-9fe7-6b18b1856921';
const thirdId = 'e1a2b3c4-5892-4989-9fe7-6b18b1856922';
const screenPath = `/t/tenant-a/customers/${customerId}/invoices`;

const customers: CustomerItem[] = [{ id: customerId, code: 'C01', name: 'Sample Buyer A (synthetic)' }];

const first: CustomerInvoiceItem = {
  id: firstId,
  number: 'tenant-a-202611-C01-1',
  status: 'superseded',
  issueDate: '2026-12-19',
  correctsInvoiceId: null,
  settlementRunId: '11111111-2222-4333-8444-555555555555',
  createdAtUtc: '2026-12-19T14:00:00Z',
  totalYen: 50911,
};
const second: CustomerInvoiceItem = {
  ...first,
  id: secondId,
  number: 'tenant-a-202611-C01-2',
  status: 'issued',
  correctsInvoiceId: firstId,
  createdAtUtc: '2026-12-19T14:04:00Z',
  totalYen: 50905,
};

const fetchMock = vi.fn<typeof fetch>();
/** What each path answers; a path not listed never answers. */
let answers: Map<string, () => Response | Promise<Response>>;

beforeEach(async () => {
  answers = new Map([['/t/tenant-a/customers', () => answer(200, customers)]]);
  fetchMock.mockImplementation((input) => {
    const reply = answers.get(String(input));
    return reply ? Promise.resolve(reply()) : new Promise<Response>(() => {});
  });
  vi.stubGlobal('fetch', fetchMock);
  await showTestText();
});

afterEach(() => {
  cleanup();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
});

function answerMonth(month: string, body: unknown): void {
  answers.set(`${screenPath}?month=${month}`, () => answer(200, body));
}

/** The paths requested so far, in order. */
function requests(): string[] {
  return fetchMock.mock.calls.map(([input]) => String(input));
}

async function settle(): Promise<void> {
  await act(async () => {
    await new Promise((resolve) => setTimeout(resolve, 0));
  });
}

/** The table's body, a row at a time. */
async function bodyRows(): Promise<HTMLElement[]> {
  const table = await screen.findByRole('table', { name: 'invoices.title' });
  return within(table).getAllByRole('row').slice(1);
}

function cellTexts(row: HTMLElement): (string | null)[] {
  return within(row).getAllByRole('cell').map((cell) => cell.textContent);
}

describe("a customer's invoices of a month", () => {
  test("lists the month's invoices in the API's order, each number a link to its invoice", async () => {
    answerMonth('2026-11', [first, second]);

    renderAt(`${screenPath}?month=2026-11`);
    const rows = await bodyRows();

    expect(rows.map(cellTexts)).toEqual([
      [
        'tenant-a-202611-C01-1',
        'invoiceStatus.superseded',
        'December 19, 2026',
        'invoices.supersededBy tenant-a-202611-C01-2',
        '¥50,911',
      ],
      [
        'tenant-a-202611-C01-2',
        'invoiceStatus.issuedinvoiceStatus.current',
        'December 19, 2026',
        'invoices.corrects tenant-a-202611-C01-1',
        '¥50,905',
      ],
    ]);
    expect(screen.getByRole('link', { name: 'tenant-a-202611-C01-1' }).getAttribute('href')).toBe(
      `/t/tenant-a/invoices/${firstId}`,
    );
    expect(screen.getByRole('link', { name: 'tenant-a-202611-C01-2' }).getAttribute('href')).toBe(
      `/t/tenant-a/invoices/${secondId}`,
    );
    expect(screen.getByText('invoices.howCorrectionsWork')).toBeTruthy();
  });

  test('the standing invoice is tagged Current; the superseded one is greyed, tagged, its total struck through', async () => {
    answerMonth('2026-11', [first, second]);

    renderAt(`${screenPath}?month=2026-11`);
    const [old, standing] = await bodyRows();

    expect(within(standing!).getByText('invoiceStatus.current').closest('.cds--tag--green')).not.toBeNull();
    expect(within(standing!).getByText('invoiceStatus.issued').closest('.cds--tag--blue')).not.toBeNull();
    expect(within(standing!).getByText('¥50,905').closest('s')).toBeNull();
    expect(standing!.className).not.toContain('invoices__superseded');

    expect(within(old!).getByText('invoiceStatus.superseded').closest('.cds--tag--gray')).not.toBeNull();
    expect(within(old!).queryByText('invoiceStatus.current')).toBeNull();
    const total = within(old!).getByText('¥50,911');
    expect(total.tagName).toBe('S');
    expect(total.className).toBe('invoices__old-total');
    expect(old!.className).toContain('invoices__superseded');
  });

  test('the chain links each way, and an invoice in its middle has both links', async () => {
    const middle: CustomerInvoiceItem = { ...second, status: 'superseded' };
    const third: CustomerInvoiceItem = {
      ...second,
      id: thirdId,
      number: 'tenant-a-202611-C01-3',
      correctsInvoiceId: secondId,
    };
    answerMonth('2026-11', [first, middle, third]);

    renderAt(screenPath);
    const rows = await bodyRows();

    const chain = rows.map((row) =>
      within(within(row).getAllByRole('cell')[3]!)
        .getAllByRole('link')
        .map((link) => [link.textContent, link.getAttribute('href')]),
    );
    expect(chain).toEqual([
      [['invoices.supersededBy tenant-a-202611-C01-2', `/t/tenant-a/invoices/${secondId}`]],
      [
        ['invoices.corrects tenant-a-202611-C01-1', `/t/tenant-a/invoices/${firstId}`],
        ['invoices.supersededBy tenant-a-202611-C01-3', `/t/tenant-a/invoices/${thirdId}`],
      ],
      [['invoices.corrects tenant-a-202611-C01-2', `/t/tenant-a/invoices/${secondId}`]],
    ]);
  });

  test('an invoice whose correction is still a draft stays Current, and the draft has no issue date', async () => {
    answerMonth('2026-11', [
      { ...first, status: 'issued' },
      { ...second, status: 'draft', issueDate: null },
    ]);

    renderAt(screenPath);
    const rows = await bodyRows();

    expect(rows.map(cellTexts)).toEqual([
      ['tenant-a-202611-C01-1', 'invoiceStatus.issuedinvoiceStatus.current', 'December 19, 2026', '', '¥50,911'],
      ['tenant-a-202611-C01-2', 'invoiceStatus.draft', '', 'invoices.corrects tenant-a-202611-C01-1', '¥50,905'],
    ]);
  });

  test('a month with a correction links to what it changed', async () => {
    answerMonth('2026-11', [first, second]);

    renderAt(screenPath);
    await bodyRows();

    expect(screen.getByRole('link', { name: 'correction.fromMonth' }).getAttribute('href')).toBe(
      `/t/tenant-a/customers/${customerId}/correction?month=2026-11`,
    );
  });

  test.each<[string, CustomerInvoiceItem[]]>([
    ['no invoice', []],
    ['one invoice', [{ ...first, status: 'issued' }]],
    ['a correction still a draft', [{ ...first, status: 'issued' }, { ...second, status: 'draft', issueDate: null }]],
  ])('a month with %s has no such link', async (_, invoices) => {
    answerMonth('2026-11', invoices);

    renderAt(screenPath);
    await bodyRows();

    expect(screen.queryByRole('link', { name: 'correction.fromMonth' })).toBeNull();
  });

  test('figures and dates follow the language', async () => {
    answerMonth('2026-11', [second]);

    renderAt(screenPath);
    await bodyRows();
    await act(() => chooseLanguage('ja'));

    const table = screen.getByRole('table', { name: 'invoices.title (ja)' });
    expect(within(table).getByText('2026年12月19日')).toBeTruthy();
    expect(within(table).getByText('￥50,905')).toBeTruthy();
    expect(screen.getByText('2026年11月')).toBeTruthy();
    await act(() => chooseLanguage('en'));
  });

  test("shows the customer's name as its title, and the way back to the tenant's customers", async () => {
    answerMonth('2026-11', [second]);

    renderAt(screenPath);
    await screen.findByRole('heading', { level: 1, name: 'Sample Buyer A (synthetic)' });

    const breadcrumb = screen.getByRole('navigation', { name: 'customers.breadcrumb' });
    expect(within(breadcrumb).getByRole('link', { name: 'demo.breadcrumb' })).toBeTruthy();
    expect(within(breadcrumb).getByRole('link', { name: 'retailer.a' }).getAttribute('href')).toBe('/t/tenant-a/customers');
    expect(within(breadcrumb).getByText('Sample Buyer A (synthetic)')).toBeTruthy();
  });

  test.each([
    ['fails', () => answer(500)],
    ['has another shape', () => answer(200, { customers })],
    ['does not hold the customer', () => answer(200, [])],
  ])('when the read of the customers %s, the invoices show under the screen’s own title, with no error', async (_, reply) => {
    answers.set('/t/tenant-a/customers', reply);
    answerMonth('2026-11', [second]);

    renderAt(screenPath);
    expect(await bodyRows()).toHaveLength(1);
    await settle();

    expect(screen.getByRole('heading', { level: 1, name: 'invoices.title' })).toBeTruthy();
    expect(screen.queryByRole('alert')).toBeNull();
  });
});

describe('the month', () => {
  test('without a month in the URL the screen opens on 2026-11', async () => {
    answerMonth('2026-11', [second]);

    renderAt(screenPath);
    await bodyRows();

    expect(screen.getByText('November 2026')).toBeTruthy();
    expect(requests().sort()).toEqual(['/t/tenant-a/customers', `${screenPath}?month=2026-11`]);
  });

  test('a step forward and back changes the URL and sends one read for each month', async () => {
    answerMonth('2026-11', [second]);
    answerMonth('2026-12', []);

    renderAt(`${screenPath}?month=2026-11`);
    await bodyRows();
    fetchMock.mockClear();

    fireEvent.click(screen.getByRole('button', { name: 'invoices.nextMonth' }));
    await screen.findByText('invoices.empty December 2026');
    expect(currentPath()).toBe(screenPath);
    expect(currentSearch()).toBe('?month=2026-12');
    expect(requests()).toEqual([`${screenPath}?month=2026-12`]);

    fireEvent.click(screen.getByRole('button', { name: 'invoices.previousMonth' }));
    await screen.findByText('tenant-a-202611-C01-2');
    expect(currentSearch()).toBe('?month=2026-11');
    expect(requests()).toEqual([`${screenPath}?month=2026-12`, `${screenPath}?month=2026-11`]);
  });

  test('a step crosses the year', async () => {
    renderAt(`${screenPath}?month=2026-12`);
    fireEvent.click(screen.getByRole('button', { name: 'invoices.nextMonth' }));
    expect(currentSearch()).toBe('?month=2027-01');
    fireEvent.click(screen.getByRole('button', { name: 'invoices.previousMonth' }));
    expect(currentSearch()).toBe('?month=2026-12');
    await settle();
  });

  test('the first and last months the API takes have no step past them', async () => {
    renderAt(`${screenPath}?month=0001-01`);
    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'invoices.previousMonth' }).disabled).toBe(true);
    cleanup();
    renderAt(`${screenPath}?month=9999-12`);
    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'invoices.nextMonth' }).disabled).toBe(true);
    await settle();
  });

  test('a step while a read is pending aborts it, and only the new month’s answer shows', async () => {
    let answerLate: (response: Response) => void = () => {};
    answers.set(`${screenPath}?month=2026-11`, () => new Promise<Response>((resolve) => (answerLate = resolve)));
    answerMonth('2026-12', [{ ...second, number: 'tenant-a-202612-C01-1', correctsInvoiceId: null }]);

    renderAt(`${screenPath}?month=2026-11`);
    await settle();
    const pending = fetchMock.mock.calls.find(([input]) => String(input).endsWith('month=2026-11'))?.[1]?.signal;
    expect(pending?.aborted).toBe(false);

    fireEvent.click(screen.getByRole('button', { name: 'invoices.nextMonth' }));
    expect(pending?.aborted).toBe(true);
    await screen.findByText('tenant-a-202612-C01-1');

    answerLate(answer(200, [second]));
    await settle();
    expect(screen.getByText('tenant-a-202612-C01-1')).toBeTruthy();
    expect(screen.queryByText('tenant-a-202611-C01-2')).toBeNull();
  });

  test('a month with no invoices says so in the table', async () => {
    answerMonth('2026-10', []);

    renderAt(`${screenPath}?month=2026-10`);
    const rows = await bodyRows();

    expect(rows.map(cellTexts)).toEqual([['invoices.empty October 2026']]);
  });
});

describe('what the screen cannot show', () => {
  test.each(['2026-13', '2026-00', '2026-1', '202611', '0000-01', '2026-11-01', 'november', ''])(
    'a month written "%s" is not found, with no request',
    async (month) => {
      renderAt(`${screenPath}?month=${month}`);
      await settle();

      expect(screen.getByRole('heading', { level: 1, name: 'notFound.title' })).toBeTruthy();
      expect(fetchMock).not.toHaveBeenCalled();
    },
  );

  test.each(['/t/tenant-a/customers/C01/invoices', `/t/no%20such/customers/${customerId}/invoices`])(
    'a path that can name no customer, %s, is not found, with no request',
    async (path) => {
      renderAt(path);
      await settle();

      expect(screen.getByRole('heading', { level: 1, name: 'notFound.title' })).toBeTruthy();
      expect(fetchMock).not.toHaveBeenCalled();
    },
  );

  test('a customer the API does not know is not found', async () => {
    answers.set(`${screenPath}?month=2026-11`, () => answer(404));

    renderAt(screenPath);

    expect(await screen.findByRole('heading', { level: 1, name: 'notFound.title' })).toBeTruthy();
  });

  test.each([
    ['an object', { invoices: [] }],
    ['null', null],
    ['an id that is not a GUID', [{ ...second, id: '../runs' }]],
    ["a corrected invoice's id that is not a GUID", [{ ...second, correctsInvoiceId: '../runs' }]],
    ['an invoice without its total', [{ ...second, totalYen: undefined }]],
    ['a status the page does not know', [{ ...second, status: 'void' }]],
    ['a date that is none', [{ ...second, issueDate: 'soon' }]],
  ])('a 200 whose body is not the list, %s, shows the error state', async (_, body) => {
    answerMonth('2026-11', body);

    renderAt(screenPath);

    expect((await screen.findByRole('alert')).textContent).toContain('state.error.title');
    expect(screen.getByRole('button', { name: 'state.error.retry' })).toBeTruthy();
  });
});
