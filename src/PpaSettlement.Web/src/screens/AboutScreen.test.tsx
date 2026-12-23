import { cleanup, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import specification from '../../../../SPEC.md?raw';
import { renderAt, showPayloads, showTestText } from '../test/page';
import { counts } from './aboutCounts';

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
const textsOf = (elements: Iterable<Element>) => [...elements].map((element) => element.textContent);

describe('About', () => {
  test('says how it was built, what it runs on and what it leaves out, and reads no data', () => {
    renderAt('/about');

    expect(main().getByRole('heading', { level: 1, name: 'about.title' })).toBeTruthy();
    expect(textsOf(main().getAllByRole('heading', { level: 2 }))).toEqual([
      'about.built.title',
      'about.runs.title',
      'about.leftOut.title',
      'Vitalii Slobolinskyi',
    ]);
    expect(main().getByText('about.built.who')).toBeTruthy();
    expect(textsOf(screen.getByRole('main').querySelectorAll('.about__left-out li'))).toEqual(
      ['contracts', 'prices', 'charges', 'readings', 'signIn'].map((item) => `about.leftOut.${item}`),
    );
    expect(fetchMock).not.toHaveBeenCalled();
  });

  test("the kinds' counts sum to the total shown, in the bars and in the table", () => {
    renderAt('/about');

    const shown = Number(main().getByRole('heading', { name: /^about\.tests\.title/ }).textContent!.split(' ')[1]);
    const bars = textsOf(
      main().getByRole('img', { name: 'about.tests.chart' }).querySelectorAll('.bar-rows__figure'),
    ).map(Number);
    const cells = textsOf(
      within(main().getByRole('table', { name: 'about.tests.table', hidden: true })).getAllByRole('cell', { hidden: true }),
    ).map(Number);

    const { integration, unit, generated, worked } = counts.service;
    expect(bars).toEqual([integration, unit, generated, worked]);
    expect(cells).toEqual(bars);
    expect(bars.reduce((sum, count) => sum + count, 0)).toBe(shown);
    expect(main().getByText(`about.tests.hint ${counts.version} ${counts.page} ${counts.browser}`)).toBeTruthy();
  });

  test("counts the specification's rules, each with what it prevents, its test and its source", () => {
    renderAt('/about');

    const rules = specification.split(/^(?=\*\*[A-Z]\d+\. )/m).slice(1);
    expect(rules).toHaveLength(counts.rules);
    for (const rule of rules) {
      for (const part of ['Prevents', 'Test', 'Source']) {
        expect(rule, rule.split('\n')[0]).toContain(`\n- ${part}: `);
      }
    }
    expect(main().getByText(`about.built.specification ${counts.rules}`)).toBeTruthy();
  });

  test('sets the region over the API and the database, and not over the site', () => {
    renderAt('/about');

    expect([...document.querySelectorAll('.about__part')].map((part) => textsOf(part.children))).toEqual([
      ['about.runs.browser', 'about.runs.site', 'React, TypeScript, Carbon'],
      ['about.runs.region', 'about.runs.api', '.NET 10, ASP.NET Core'],
      ['about.runs.region', 'about.runs.database', 'Azure SQL, EF Core'],
    ]);
  });

  test('leads out in a new tab, says so, and gives the other page no hold on this one', () => {
    renderAt('/about');

    for (const [name, href] of [
      ['about.built.read', 'https://github.com/VSlobolinskyi/PPA/blob/main/SPEC.md'],
      ['shell.links.code', 'https://github.com/VSlobolinskyi/PPA'],
      ['shell.links.portfolio', 'https://slobolinskyi.vercel.app'],
      ['LinkedIn', 'https://www.linkedin.com/in/vitalii-slobolinskyi-5a0973184/'],
    ]) {
      const link = main().getByRole('link', { name: `${name} shell.newTab` });
      expect(link.getAttribute('href')).toBe(href);
      expect(link.getAttribute('target')).toBe('_blank');
      expect(link.getAttribute('rel')).toBe('noopener noreferrer');
    }
  });

  test.each(['en', 'ja'] as const)('fills every value its texts take, in %s', async (language) => {
    await showPayloads(language);
    renderAt('/about');

    expect(screen.getByRole('main').textContent).not.toMatch(/\{\{|undefined|NaN/);
  });
});
