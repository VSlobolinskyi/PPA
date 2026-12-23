import { act, cleanup, render } from '@testing-library/react';
import { useEffect } from 'react';
import { MemoryRouter, useNavigate, type NavigateFunction } from 'react-router';
import { afterEach, beforeEach, describe, expect, test } from 'vitest';
import { currentPath, currentSearch, PathProbe, showTestText } from '../test/page';
import { AppRoutes } from './AppRoutes';

const page = document.documentElement;
let navigate: NavigateFunction;

/** Hands the router's own `navigate` to the test. */
function Navigator() {
  const current = useNavigate();
  useEffect(() => {
    navigate = current;
  }, [current]);
  return null;
}

const open = (to: string, replace = false) => act(async () => navigate(to, { replace }));
const move = (steps: number) => act(async () => navigate(steps));

beforeEach(async () => {
  await showTestText();
  render(
    <MemoryRouter initialEntries={['/']}>
      <Navigator />
      <AppRoutes />
      <PathProbe />
    </MemoryRouter>,
  );
  page.scrollTop = 700;
});

afterEach(() => {
  cleanup();
  page.scrollTop = 0;
});

describe('the scroll', () => {
  test.each([
    ['pushed', false],
    ['put in place of the last one', true],
  ])('is at the top of a new path, %s', async (_, replace) => {
    await open('/features', replace);

    expect(currentPath()).toBe('/features');
    expect(page.scrollTop).toBe(0);
  });

  test('is left to the browser on back and forward', async () => {
    await open('/features');
    page.scrollTop = 500;

    await move(-1);
    expect(currentPath()).toBe('/');
    expect(page.scrollTop).toBe(500);

    await move(1);
    expect(currentPath()).toBe('/features');
    expect(page.scrollTop).toBe(500);
  });

  test('stays where it is when only the query or the hash changes', async () => {
    await open('/?month=2026-11');
    expect(currentSearch()).toBe('?month=2026-11');
    expect(page.scrollTop).toBe(700);

    await open('/?month=2026-11#total');
    expect(page.scrollTop).toBe(700);
  });
});
