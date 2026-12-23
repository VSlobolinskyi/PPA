import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { StrictMode, useEffect } from 'react';
import { MemoryRouter, useNavigate, type NavigateFunction } from 'react-router';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import { monthlyPauseAfterSeconds } from '../screens/ReadStates';
import { answer, showTestText } from '../test/page';
import { WakeNotice } from './WakeNotice';

const fetchMock = vi.fn<typeof fetch>();
let visibility: DocumentVisibilityState;
let navigate: NavigateFunction;

/** Hands the router's own `navigate` to the test. */
function Navigator() {
  const current = useNavigate();
  useEffect(() => {
    navigate = current;
  }, [current]);
  return null;
}

/** Loads the page at `path`, as a new visit or a reload does: the notice alone, so every request is its own. */
async function load(path: string): Promise<void> {
  cleanup();
  render(
    <MemoryRouter initialEntries={[path]}>
      <Navigator />
      <WakeNotice />
    </MemoryRouter>,
  );
  await advance(0);
}

const open = (path: string) => act(async () => navigate(path));

/** Lets pending promises settle and moves the fake clock on by `seconds`, inside React's act. */
async function advance(seconds: number): Promise<void> {
  await act(async () => {
    await vi.advanceTimersByTimeAsync(seconds * 1000);
  });
}

const asleep = (seconds = 30) => answer(503, undefined, { 'Retry-After': String(seconds) });
const awake = () => answer(200, []);

const status = () => screen.getByRole('status');
const waking = 'wake.waking.titlewake.waking.body';
const ready = 'wake.ready.title';

/** Nothing of the notice is on screen: no words, no link, no button. */
function expectNoNotice() {
  expect(status().textContent).toBe('');
  expect(screen.queryByRole('link')).toBeNull();
  expect(screen.queryByRole('button')).toBeNull();
}

beforeEach(async () => {
  await showTestText();
  vi.useFakeTimers();
  vi.stubGlobal('fetch', fetchMock);
  visibility = 'visible';
  vi.spyOn(document, 'visibilityState', 'get').mockImplementation(() => visibility);
  window.sessionStorage.clear();
});

afterEach(() => {
  cleanup();
  fetchMock.mockReset();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  vi.useRealTimers();
  window.sessionStorage.clear();
});

describe('the read that wakes the database', () => {
  test('answered 200 at first, it shows nothing, and neither another page nor a reload sends it again', async () => {
    fetchMock.mockImplementation(async () => awake());

    await load('/');
    expect(fetchMock.mock.calls.map(([url]) => url)).toEqual(['/t/tenant-a/customers']);
    expectNoNotice();

    await open('/features');
    await load('/');
    await advance(600);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expectNoNotice();
  });

  test('answered 503, it shows the wait, on another page too, then that the demo is ready', async () => {
    fetchMock.mockResolvedValueOnce(asleep()).mockResolvedValueOnce(awake());

    await load('/');
    expect(status().textContent).toBe(waking);
    expect(screen.queryByRole('link')).toBeNull();

    await open('/features');
    await advance(29);
    expect(status().textContent).toBe(waking);
    expect(fetchMock).toHaveBeenCalledTimes(1);

    await advance(1);
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(status().textContent).toBe(ready);
    expect(screen.getByRole('link', { name: 'shell.openDemo' }).getAttribute('href')).toBe('/t/tenant-a/customers');

    await advance(600);
    await load('/');
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expectNoNotice();
  });

  test.each([429, 500, 404])('answered %i, at first or after a wait, it shows nothing and is over', async (code) => {
    fetchMock.mockResolvedValueOnce(answer(code, undefined, { 'Retry-After': '1' }));
    await load('/');
    await advance(600);
    expectNoNotice();
    expect(fetchMock).toHaveBeenCalledTimes(1);

    window.sessionStorage.clear();
    fetchMock.mockResolvedValueOnce(asleep()).mockResolvedValueOnce(answer(code, undefined, { 'Retry-After': '1' }));
    await load('/');
    expect(status().textContent).toBe(waking);
    await advance(600);
    expectNoNotice();
    expect(fetchMock).toHaveBeenCalledTimes(3);
  });

  test('it gives up at the limit of the wait', async () => {
    fetchMock.mockImplementation(async () => asleep());
    await load('/');

    await advance(monthlyPauseAfterSeconds - 1);
    expect(status().textContent).toBe(waking);
    await advance(1);
    expectNoNotice();
    expect(fetchMock).toHaveBeenCalledTimes(1 + monthlyPauseAfterSeconds / 30);

    await advance(3600);
    expect(fetchMock).toHaveBeenCalledTimes(1 + monthlyPauseAfterSeconds / 30);
  });

  test('it does not begin a wait longer than the limit', async () => {
    fetchMock.mockImplementation(async () => asleep(monthlyPauseAfterSeconds + 1));
    await load('/');
    await advance(3600);
    expectNoNotice();
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  test('a hidden tab sends nothing until it is seen', async () => {
    fetchMock.mockImplementation(async () => awake());
    visibility = 'hidden';
    await load('/');
    await advance(600);
    expect(fetchMock).not.toHaveBeenCalled();

    visibility = 'visible';
    for (let times = 0; times < 2; times++) {
      fireEvent(document, new Event('visibilitychange'));
      await advance(0);
    }
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  test('a reload during the wait sends it again', async () => {
    fetchMock.mockResolvedValueOnce(asleep()).mockResolvedValueOnce(asleep()).mockResolvedValueOnce(awake());
    await load('/');
    await advance(10);

    await load('/features');
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(status().textContent).toBe(waking);
    await advance(30);
    expect(status().textContent).toBe(ready);
    expect(fetchMock).toHaveBeenCalledTimes(3);
  });

  test('a reload on a demo screen during the wait sends it again only from the next site page', async () => {
    fetchMock.mockResolvedValueOnce(asleep()).mockResolvedValueOnce(awake());
    await load('/');
    await load('/t/tenant-a/customers');
    await advance(600);
    expect(fetchMock).toHaveBeenCalledTimes(1);

    await open('/');
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  test('a visit that opens on a demo screen sends nothing, on the site’s pages neither', async () => {
    await load('/t/tenant-b/customers');
    await open('/');
    await load('/features');
    await advance(600);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  test('a path with no page sends nothing', async () => {
    await load('/no-such-page');
    await advance(600);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  test('with the browser’s storage blocked it is still sent once, and closing the notice holds', async () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new DOMException('Blocked.', 'SecurityError');
    });
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new DOMException('Blocked.', 'SecurityError');
    });
    fetchMock.mockResolvedValueOnce(asleep()).mockResolvedValueOnce(awake());
    await load('/');
    fireEvent.click(screen.getByRole('button', { name: 'wake.close' }));
    await open('/features');
    await advance(600);
    expectNoNotice();
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  test('mounted twice, as React’s strict mode does, it leaves one read running', async () => {
    const signals: AbortSignal[] = [];
    fetchMock.mockImplementation(async (_, init) => {
      signals.push(init!.signal!);
      return asleep();
    });
    render(
      <StrictMode>
        <MemoryRouter>
          <WakeNotice />
        </MemoryRouter>
      </StrictMode>,
    );
    await advance(0);
    expect(signals.map(({ aborted }) => aborted)).toEqual([true, false]);
    await advance(30);
    expect(fetchMock).toHaveBeenCalledTimes(3);
  });
});

describe('the notice', () => {
  test('closed, it stays closed for the visit, while the read goes on', async () => {
    fetchMock.mockResolvedValueOnce(asleep()).mockResolvedValueOnce(asleep()).mockResolvedValueOnce(awake());
    await load('/');
    fireEvent.click(screen.getByRole('button', { name: 'wake.close' }));
    expectNoNotice();

    await open('/features');
    expectNoNotice();
    await load('/');
    expectNoNotice();
    await advance(30);
    expect(fetchMock).toHaveBeenCalledTimes(3);
    expectNoNotice();
  });

  test('once a demo screen has opened, does not come back, waking or ready, while the read goes on', async () => {
    fetchMock.mockResolvedValueOnce(asleep()).mockResolvedValueOnce(asleep()).mockResolvedValueOnce(awake());
    await load('/');
    await advance(35);
    expect(status().textContent).toBe(waking);

    await open('/t/tenant-a/customers');
    expectNoNotice();
    await advance(5);
    await open('/');
    expectNoNotice();

    await advance(20);
    expect(fetchMock).toHaveBeenCalledTimes(3);
    expectNoNotice();
  });

  test('once a demo screen has opened, does not come back after a reload either', async () => {
    fetchMock.mockImplementation(async () => asleep());
    await load('/');
    await open('/t/tenant-a/customers');

    await load('/');
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expectNoNotice();
  });

  test('saying that the demo is ready, goes when a demo screen opens', async () => {
    fetchMock.mockResolvedValueOnce(asleep()).mockResolvedValueOnce(awake());
    await load('/');
    await advance(30);
    expect(status().textContent).toBe(ready);

    await open('/t/tenant-a/customers');
    expectNoNotice();
    await open('/');
    expectNoNotice();
  });

  test('its words’ element is there first and stays the same one, and it takes no focus', async () => {
    fetchMock.mockResolvedValueOnce(asleep()).mockResolvedValueOnce(awake());
    visibility = 'hidden';
    await load('/');
    const words = status();
    visibility = 'visible';
    fireEvent(document, new Event('visibilitychange'));
    await advance(0);
    expect(words.textContent).toBe(waking);

    await open('/features');
    await advance(30);
    expect(words.textContent).toBe(ready);
    expect(status()).toBe(words);
    expect(words.querySelector('a, button')).toBeNull();
    expect(document.activeElement).toBe(document.body);
  });
});
