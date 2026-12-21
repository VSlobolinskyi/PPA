import { cleanup, render } from '@testing-library/react';
import { useTranslation } from 'react-i18next';
import { afterEach, describe, expect, test } from 'vitest';
import i18n, { payloads, type Language } from '.';
import { showPayloads } from '../test/page';
import { keys, placeholders, type Key } from './keys';

afterEach(async () => {
  cleanup();
  await showPayloads('en');
});

/** The names of the values a text takes, in order of name: each written `{{name}}`. */
function placeholdersIn(text: unknown): string[] {
  return [...String(text).matchAll(/\{\{(.*?)\}\}/g)].map(([, name = '']) => name).sort();
}

/**
 * What is wrong with one language's payload against keys.ts: keys missing or extra, values empty or still a key, and
 * values that do not hold exactly their key's placeholders.
 */
function payloadFaults(language: Language) {
  const payload: Record<string, unknown> = payloads[language];
  const listed = new Set<string>(keys);
  return {
    missing: keys.filter((key) => !(key in payload)),
    extra: Object.keys(payload).filter((key) => !listed.has(key)),
    empty: keys.filter((key) => typeof payload[key] !== 'string' || payload[key].trim() === ''),
    equalToKey: keys.filter((key) => payload[key] === key),
    placeholders: keys.filter(
      (key) => placeholdersIn(payload[key]).join() !== [...(placeholders[key] ?? [])].sort().join(),
    ),
  };
}

const noFaults = { missing: [], extra: [], empty: [], equalToKey: [], placeholders: [] };

test('keys.ts names each key once', () => {
  expect(new Set(keys).size).toBe(keys.length);
});

test('en.json holds exactly the keys of keys.ts, none empty or equal to its key, each with its placeholders', () => {
  expect(payloadFaults('en'), 'en.json against keys.ts').toEqual(noFaults);
});

test('ja.json holds exactly the keys of keys.ts, none empty or equal to its key, each with its placeholders', () => {
  expect(payloadFaults('ja'), 'ja.json against keys.ts').toEqual(noFaults);
});

/** Every key's text, each in its own element. */
function AllText() {
  const { t } = useTranslation();
  return (
    <>
      {keys.map((key) => (
        <p key={key} data-key={key}>
          {t(key)}
        </p>
      ))}
    </>
  );
}

/** The text rendered for each key, by key. */
function renderedText(): Map<Key, string | null> {
  const { container } = render(<AllText />);
  const text = new Map<Key, string | null>();
  for (const element of container.querySelectorAll<HTMLElement>('[data-key]')) {
    text.set(element.dataset.key as Key, element.textContent);
  }
  cleanup();
  return text;
}

describe('the payloads reach the screen as written', () => {
  test.each(['en', 'ja'] as const)('each %s payload string renders byte for byte as written', async (language) => {
    await showPayloads(language);
    const text = renderedText();
    for (const key of keys) {
      expect(text.get(key), key).toBe(payloads[language][key]);
    }
  });

  test('full-width and half-width characters are kept, never folded to their plain forms', async () => {
    // Full-width Latin letters and digits, an ideographic space, half-width katakana and a circled digit: each of these
    // a compatibility normalization would change.
    const fixture = 'ＰＰＡ　精算　２０２６年１１月　ｶﾀｶﾅ　①';
    expect(fixture.normalize('NFKC')).not.toBe(fixture);
    i18n.addResourceBundle('ja', 'translation', { 'start.title': fixture }, true, true);
    await i18n.changeLanguage('ja');

    expect(renderedText().get('start.title')).toBe(fixture);
  });
});
