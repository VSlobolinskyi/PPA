import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, test } from 'vitest';
import App from './App';

afterEach(cleanup);

test('the shell renders its main landmark', () => {
  render(<App />);
  expect(screen.getByRole('main')).toBeTruthy();
});
