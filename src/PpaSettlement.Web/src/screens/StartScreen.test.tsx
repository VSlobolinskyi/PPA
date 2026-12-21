import { cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import { currentPath, renderAt, showTestText } from '../test/page';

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

describe('the start screen', () => {
  test('offers the two tenants, each with its one line, and reads no data', () => {
    renderAt('/');

    expect(screen.getByRole('heading', { level: 1, name: 'start.title' })).toBeTruthy();
    expect(screen.getByText('start.introService')).toBeTruthy();
    expect(screen.getByText('start.introTenants')).toBeTruthy();
    expect(screen.getByRole('heading', { level: 2, name: 'start.chooseTenant' })).toBeTruthy();

    const links = within(screen.getByRole('list')).getAllByRole('link');
    expect(links.map((link) => link.getAttribute('href'))).toEqual(['/t/tenant-a/customers', '/t/tenant-b/customers']);
    expect(within(links[0]!).getByText('tenant-a')).toBeTruthy();
    expect(within(links[0]!).getByText('start.tenantA')).toBeTruthy();
    expect(within(links[1]!).getByText('tenant-b')).toBeTruthy();
    expect(within(links[1]!).getByText('start.tenantB')).toBeTruthy();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  test('carries the line on synthetic data in its text, and has no footer', () => {
    const { container } = renderAt('/');

    expect(screen.getAllByText('shell.synthetic')).toHaveLength(1);
    expect(container.querySelector('footer')).toBeNull();
  });

  test('has the header with the product name, no tenant, and the language switch', () => {
    renderAt('/');

    const banner = screen.getByRole('banner');
    expect(within(banner).getByRole('link', { name: 'PPA settlement' }).getAttribute('href')).toBe('/');
    expect(within(banner).queryByText('shell.tenantTag')).toBeNull();
    expect(within(banner).getByRole('tab', { name: 'EN' })).toBeTruthy();
    expect(within(banner).getByRole('tab', { name: '日本語' })).toBeTruthy();
  });

  test("a tenant's tile opens its customers in the page, with no reload", () => {
    renderAt('/');

    const tile = screen.getByRole('link', { name: /tenant-b/ });
    const notPrevented = fireEvent.click(tile);

    expect(notPrevented).toBe(false);
    expect(currentPath()).toBe('/t/tenant-b/customers');
    expect(screen.getByRole('heading', { level: 1, name: 'customers.title' })).toBeTruthy();
  });
});
