import { describe, expect, it } from 'vitest';
import { contentSecurityPolicy, contentSecurityPolicyFor, contentSecurityPolicyTag } from '../vite.config';

// The build's Content-Security-Policy plugin (vite.config.ts): the policy it derives from VITE_API_ORIGIN, the values
// it refuses, and the meta tag it writes.
describe('contentSecurityPolicyFor', () => {
  it('names the API origin in connect-src beside the page itself', () => {
    expect(contentSecurityPolicyFor('https://app-ppa.azurewebsites.net')).toBe(
      "default-src 'self'; connect-src 'self' https://app-ppa.azurewebsites.net",
    );
  });

  it('drops one trailing slash', () => {
    expect(contentSecurityPolicyFor('https://api.example.com/')).toBe(
      "default-src 'self'; connect-src 'self' https://api.example.com",
    );
  });

  it('keeps a port', () => {
    expect(contentSecurityPolicyFor('https://api.example.com:8443')).toBe(
      "default-src 'self'; connect-src 'self' https://api.example.com:8443",
    );
  });

  it.each(['http://127.0.0.1:7450', 'http://localhost:7450'])('accepts the loopback origin %s', (origin) => {
    expect(contentSecurityPolicyFor(origin)).toBe(`default-src 'self'; connect-src 'self' ${origin}`);
  });

  it.each([undefined, '', '/'])('fails, naming the variable, when it is unset (%j)', (value) => {
    expect(() => contentSecurityPolicyFor(value)).toThrow('VITE_API_ORIGIN is not set');
  });

  it.each([
    ['a path', 'https://api.example.com/t'],
    ['a query', 'https://api.example.com?x=1'],
    ['not a URL', 'api.example.com'],
    ['http', 'http://api.example.com'],
    ['another scheme', 'ftp://api.example.com'],
    ['a semicolon that would start another directive', 'https://x.net;script-src'],
    ['a wildcard', 'https://*.example.com'],
    ['a double quote', 'https://a"b.example.com'],
    ['a single quote', "https://a'b.example.com"],
    ['a comma', 'https://a.example.com,https://b.example.com'],
    ['a space', 'https://a.example.com https://b.example.com'],
    ['a user name', 'https://user@api.example.com'],
    ['a host in capitals', 'https://API.example.com'],
    ['the default port', 'https://api.example.com:443'],
    ['a port out of range', 'https://a:99999'],
    ['another http host', 'http://api.example.com:7450'],
    ['a loopback host with no port', 'http://127.0.0.1'],
    ['a user name before a loopback host', 'http://user@127.0.0.1:7450'],
    ['a path after a loopback origin', 'http://127.0.0.1:7450/t'],
    ['a loopback host in capitals', 'http://LOCALHOST:7450'],
    ['another loopback address', 'http://127.0.0.2:7450'],
    ['the IPv6 loopback address, which a policy cannot name', 'http://[::1]:7450'],
    ['a loopback port out of range', 'http://127.0.0.1:99999'],
  ])('fails, naming the variable, on %s', (_case, value) => {
    expect(() => contentSecurityPolicyFor(value)).toThrow('VITE_API_ORIGIN must be an https origin alone');
  });
});

describe('contentSecurityPolicy, the plugin', () => {
  it('applies to the build alone', () => {
    expect(contentSecurityPolicy('https://api.example.com').apply).toBe('build');
  });

  it('writes the policy as a meta tag first in the head', () => {
    const plugin = contentSecurityPolicy('https://api.example.com');
    (plugin.configResolved as () => void)();
    expect((plugin.transformIndexHtml as () => unknown)()).toEqual([
      contentSecurityPolicyTag("default-src 'self'; connect-src 'self' https://api.example.com"),
    ]);
    expect(contentSecurityPolicyTag('p')).toEqual({
      tag: 'meta',
      attrs: { 'http-equiv': 'Content-Security-Policy', content: 'p' },
      injectTo: 'head-prepend',
    });
  });

  it('fails when the build starts without a valid origin', () => {
    const plugin = contentSecurityPolicy('https://x.net;script-src');
    expect(() => (plugin.configResolved as () => void)()).toThrow('VITE_API_ORIGIN must be an https origin alone');
  });
});
