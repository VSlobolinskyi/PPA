import { act, cleanup, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, test, vi } from 'vitest';
import App from './App';

const fetchMock = vi.fn<typeof fetch>();

beforeEach(() => {
  vi.stubGlobal('fetch', fetchMock);
  fetchMock.mockImplementation(async () => new Response(null, { status: 503 }));
});

afterEach(() => {
  cleanup();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  window.sessionStorage.clear();
});

test('the shell renders its main landmark, and beside it the notice of the one read that wakes the database', async () => {
  await act(async () => {
    render(<App />);
  });
  expect(screen.getByRole('main')).toBeTruthy();
  expect(fetchMock).toHaveBeenCalledTimes(1);
  expect(screen.getByRole('status').textContent).not.toBe('');
});
