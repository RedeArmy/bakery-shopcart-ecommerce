// Pasa Lighthouse por las páginas públicas del frontend y resume la mediana de varias pasadas.
//   npx tsx tools/scripts/baseline/measure-lighthouse.ts --base-url http://localhost:8080 --runs 3
// Necesita Chrome o Edge instalado (CHROME_PATH lo indica) y la pila en marcha con los datos de demostración. La versión de
// Lighthouse va fijada: las puntuaciones cambian entre versiones y la comparación pierde sentido si cambia.
import { spawnSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { parseArgs } from 'node:util';
import { parseTarget } from '../lib/measurement-target.js';
import { percentile } from '../lib/latency-stats.js';

const LIGHTHOUSE = 'lighthouse@13.8.0';
const CHROME_CANDIDATES = [
  'C:/Program Files/Google/Chrome/Application/chrome.exe',
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  '/usr/bin/google-chrome',
  '/usr/bin/chromium',
  '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
];

const { values } = parseArgs({
  options: {
    'base-url': { type: 'string', default: 'http://localhost:8080' },
    runs: { type: 'string', default: '3' },
    preset: { type: 'string', default: 'mobile' },
    'allow-remote': { type: 'boolean', default: false },
  },
});

const target = parseTarget(values['base-url'], values['allow-remote']);
const runs = Number(values.runs);
const preset = values.preset === 'desktop' ? 'desktop' : 'mobile';
const chrome = process.env['CHROME_PATH'] ?? CHROME_CANDIDATES.find((path) => existsSync(path));
if (chrome === undefined || !existsSync(chrome)) {
  throw new Error('Chrome or Edge was not found: set CHROME_PATH to its executable.');
}

// npx se busca junto a Node y no en el PATH: un directorio escribible del PATH podría poner otro programa en su lugar, y sin
// shell los argumentos llegan tal cual, sin pasar por la interpretación de comillas
function npxCli(): string {
  const nodeDirectory = dirname(process.execPath);
  const candidates = [
    join(nodeDirectory, 'node_modules', 'npm', 'bin', 'npx-cli.js'),
    join(nodeDirectory, '..', 'lib', 'node_modules', 'npm', 'bin', 'npx-cli.js'),
  ];
  const found = candidates.find((path) => existsSync(path));
  if (found === undefined)
    throw new Error('npx-cli.js was not found next to this Node installation.');
  return found;
}

interface Scores {
  performance: number;
  accessibility: number;
  bestPractices: number;
  seo: number;
  fcp: number;
  lcp: number;
  tbt: number;
  cls: number;
  speedIndex: number;
  interactive: number;
}

interface LighthouseReport {
  categories: Record<string, { score: number }>;
  audits: Record<string, { numericValue: number }>;
}

function once(url: string, directory: string, index: number): Scores {
  const output = join(directory, `run-${String(index)}.json`);
  const args = [
    '--yes',
    LIGHTHOUSE,
    url,
    `--chrome-path=${chrome}`,
    '--chrome-flags=--headless=new --no-sandbox',
    '--only-categories=performance,accessibility,best-practices,seo',
    '--output=json',
    `--output-path=${output}`,
    '--quiet',
  ];
  if (preset === 'desktop') args.push('--preset=desktop');
  const result = spawnSync(process.execPath, [npxCli(), ...args], {
    stdio: ['ignore', 'ignore', 'pipe'],
    encoding: 'utf8',
  });
  if (result.status !== 0)
    throw new Error(`Lighthouse failed for ${url}: ${result.stderr.slice(0, 400)}`);
  const report = JSON.parse(readFileSync(output, 'utf8')) as LighthouseReport;
  const category = (name: string): number =>
    Math.round((report.categories[name]?.score ?? 0) * 100);
  const audit = (name: string): number => report.audits[name]?.numericValue ?? Number.NaN;
  return {
    performance: category('performance'),
    accessibility: category('accessibility'),
    bestPractices: category('best-practices'),
    seo: category('seo'),
    fcp: audit('first-contentful-paint'),
    lcp: audit('largest-contentful-paint'),
    tbt: audit('total-blocking-time'),
    cls: audit('cumulative-layout-shift'),
    speedIndex: audit('speed-index'),
    interactive: audit('interactive'),
  };
}

async function firstProductId(): Promise<number> {
  const response = await fetch(new URL('/api/v1/products?size=1', target));
  const body = (await response.json()) as { items: { idProduct: number }[] };
  const first = body.items[0];
  if (first === undefined) throw new Error('The catalogue is empty: load the demo data.');
  return first.idProduct;
}

const pages = [
  { name: 'Home', path: '/' },
  { name: 'Catalogue', path: '/catalogue' },
  { name: 'Product', path: `/catalogue/${String(await firstProductId())}` },
  { name: 'Sign in', path: '/login' },
];

const median = (samples: number[]): number => percentile(samples, 50);
const seconds = (milliseconds: number): string => (milliseconds / 1000).toFixed(2);

const directory = mkdtempSync(join(tmpdir(), 'lighthouse-'));
const rows: string[] = [];
try {
  for (const page of pages) {
    const results = Array.from({ length: runs }, (_, index) =>
      once(new URL(page.path, target).href, directory, index),
    );
    const of = (pick: (scores: Scores) => number): number => median(results.map(pick));
    rows.push(
      `| ${page.name} | ${String(of((s) => s.performance))} | ${String(of((s) => s.accessibility))} | ${String(of((s) => s.bestPractices))} | ${String(of((s) => s.seo))} | ${seconds(of((s) => s.fcp))} | ${seconds(of((s) => s.lcp))} | ${of((s) => s.tbt).toFixed(0)} | ${of((s) => s.cls).toFixed(3)} | ${seconds(of((s) => s.interactive))} |`,
    );
    process.stderr.write(`measured ${page.name}\n`);
  }
} finally {
  rmSync(directory, { recursive: true, force: true });
}

console.log(
  `Lighthouse ${LIGHTHOUSE.split('@')[1] ?? ''}, ${preset}, median of ${String(runs)} runs\n`,
);
console.log(
  [
    '| Page | Performance | Accessibility | Best practices | SEO | FCP s | LCP s | TBT ms | CLS | TTI s |',
    '|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|',
    ...rows,
  ].join('\n'),
);
