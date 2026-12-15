import { describe, expect, it } from 'vitest';
import { formatKibibytes, initialAssets } from '../lib/bundle-report.js';

describe('initialAssets', () => {
  const html = `<!doctype html><html><head>
    <link rel="icon" href="/favicon.svg" />
    <script type="module" crossorigin src="/assets/index-AbC123.js"></script>
    <link rel="modulepreload" crossorigin href="/assets/vendor-Zz9.js" />
    <link rel="stylesheet" crossorigin href="/assets/index-Q1.css" />
    </head><body><div id="root"></div></body></html>`;

  it('lists the scripts, the preloaded modules and the style sheets the page loads at the start', () => {
    expect(initialAssets(html)).toEqual([
      'assets/index-AbC123.js',
      'assets/vendor-Zz9.js',
      'assets/index-Q1.css',
    ]);
  });

  it('leaves out the icons and any address that is not a built asset', () => {
    expect(initialAssets(html)).not.toContain('favicon.svg');
    expect(initialAssets('<script src="https://cdn.example.com/x.js"></script>')).toEqual([]);
  });

  it('returns nothing for a page without assets', () => {
    expect(initialAssets('<html></html>')).toEqual([]);
  });
});

describe('formatKibibytes', () => {
  it('shows one decimal', () => {
    expect(formatKibibytes(1536)).toBe('1.5');
    expect(formatKibibytes(0)).toBe('0.0');
  });
});
