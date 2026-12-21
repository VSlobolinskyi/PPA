import { cleanup, screen, within } from '@testing-library/react';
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

describe('the routes', () => {
  test("/t/:tenant goes to the tenant's customers", () => {
    renderAt('/t/tenant-a');

    expect(currentPath()).toBe('/t/tenant-a/customers');
    expect(screen.getByRole('heading', { level: 1, name: 'customers.title' })).toBeTruthy();
  });

  test.each(['/no-such-page', '/t', '/t/tenant-a/no-such-screen', '/t/tenant-a/customers/extra'])(
    'an unknown path, %s, shows not found with the way back to the start',
    (path) => {
      renderAt(path);

      expect(screen.getByRole('heading', { level: 1, name: 'notFound.title' })).toBeTruthy();
      expect(screen.getByText('notFound.body')).toBeTruthy();
      expect(screen.getByRole('link', { name: 'notFound.back' }).getAttribute('href')).toBe('/');
      expect(within(screen.getByRole('banner')).queryByText('shell.tenantTag')).toBeNull();
      expect(fetchMock).not.toHaveBeenCalled();
    },
  );
});
