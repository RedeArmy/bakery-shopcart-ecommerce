import { join, resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { parseTarget, safeOutputPath } from '../lib/measurement-target.js';

describe('parseTarget', () => {
  it.each([
    'http://localhost:3100',
    'http://127.0.0.1:8080/',
    'https://localhost',
    'http://[::1]:5080',
  ])('accepts the local address %s', (raw) => {
    expect(parseTarget(raw, false).origin).toBe(new URL(raw).origin);
  });

  it('drops a trailing path so every request stays under the origin', () => {
    expect(parseTarget('http://localhost:3100/api/v1/', false).href).toBe('http://localhost:3100/');
  });

  it('refuses a remote host unless it is allowed on purpose', () => {
    expect(() => parseTarget('http://staging.example.com', false)).toThrow(/local/i);
    expect(parseTarget('https://staging.example.com', true).hostname).toBe('staging.example.com');
  });

  it.each([
    'file:///etc/passwd',
    'ftp://localhost',
    'javascript:alert(1)',
    'http://user:secret@localhost:3100',
    'localhost:3100',
    '',
    'not a url',
  ])('refuses %s', (raw) => {
    expect(() => parseTarget(raw, true)).toThrow();
  });

  it('refuses the cloud metadata address even when remote hosts are allowed', () => {
    expect(() => parseTarget('http://169.254.169.254/latest', true)).toThrow(
      /metadata|link-local/i,
    );
  });
});

describe('safeOutputPath', () => {
  const cwd = resolve('/work/repo');

  it('keeps a JSON file inside the working directory', () => {
    expect(safeOutputPath('results/express.json', cwd)).toBe(join(cwd, 'results', 'express.json'));
  });

  it.each(['../outside.json', '../../etc/cron.json', 'results/../../escape.json'])(
    'refuses %s, which leaves the working directory',
    (path) => {
      expect(() => safeOutputPath(path, cwd)).toThrow(/inside/i);
    },
  );

  it('refuses an absolute path outside the working directory', () => {
    expect(() => safeOutputPath(resolve('/etc/passwd.json'), cwd)).toThrow(/inside/i);
  });

  it('refuses anything that is not a JSON file', () => {
    expect(() => safeOutputPath('results/express.sh', cwd)).toThrow(/\.json/);
    expect(() => safeOutputPath('results', cwd)).toThrow(/\.json/);
  });
});
