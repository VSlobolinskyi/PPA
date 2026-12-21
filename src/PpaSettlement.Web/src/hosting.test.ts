import { describe, expect, it } from 'vitest';
import robots from '../public/robots.txt?raw';
import config from '../public/staticwebapp.config.json';

// The page's hosting files, which the build copies from public/ to dist/'s root as they are: Static Web Apps reads
// staticwebapp.config.json there, and serves robots.txt.
describe('staticwebapp.config.json', () => {
  it('serves index.html for every route but the built assets and robots.txt', () => {
    expect(config.navigationFallback).toEqual({ rewrite: '/index.html', exclude: ['/assets/*', '/robots.txt'] });
  });

  it('puts noindex and the three security headers on every response', () => {
    expect(config.globalHeaders).toEqual({
      'X-Robots-Tag': 'noindex',
      'X-Content-Type-Options': 'nosniff',
      'Referrer-Policy': 'no-referrer',
      'Content-Security-Policy': "frame-ancestors 'none'",
    });
  });
});

describe('robots.txt', () => {
  it('disallows every path to every crawler', () => {
    expect(robots.split(/\r?\n/).filter((line) => line !== '')).toEqual(['User-agent: *', 'Disallow: /']);
  });
});
