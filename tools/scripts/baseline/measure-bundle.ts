// Tamaño del frontend construido (frontend/dist): lo que se descarga al abrir la página y lo que se carga bajo demanda.
//   npm run build -w frontend && npx tsx tools/scripts/baseline/measure-bundle.ts
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative, extname } from 'node:path';
import { brotliCompressSync, gzipSync } from 'node:zlib';
import { formatKibibytes, initialAssets } from '../lib/bundle-report.js';

const root = join(import.meta.dirname, '..', '..', '..', 'frontend', 'dist');

function files(directory: string): string[] {
  return readdirSync(directory).flatMap((name) => {
    const path = join(directory, name);
    return statSync(path).isDirectory() ? files(path) : [path];
  });
}

interface Asset {
  path: string;
  raw: number;
  gzip: number;
  brotli: number;
}

const measured: Asset[] = files(root)
  .filter((path) => ['.js', '.css'].includes(extname(path)))
  .map((path) => {
    const content = readFileSync(path);
    return {
      path: relative(root, path).replaceAll('\\', '/'),
      raw: content.length,
      gzip: gzipSync(content).length,
      brotli: brotliCompressSync(content).length,
    };
  });

const initial = new Set(initialAssets(readFileSync(join(root, 'index.html'), 'utf8')));
const sum = (assets: Asset[], key: 'raw' | 'gzip' | 'brotli'): number =>
  assets.reduce((total, asset) => total + asset[key], 0);
const initialAssetsMeasured = measured.filter((asset) => initial.has(asset.path));
const lazy = measured.filter((asset) => !initial.has(asset.path));

const row = (label: string, assets: Asset[]): string =>
  `| ${label} | ${String(assets.length)} | ${formatKibibytes(sum(assets, 'raw'))} | ${formatKibibytes(sum(assets, 'gzip'))} | ${formatKibibytes(sum(assets, 'brotli'))} |`;

console.log(
  [
    '| Group | Files | Raw KiB | gzip KiB | brotli KiB |',
    '|---|---:|---:|---:|---:|',
    row('Loaded when the page opens', initialAssetsMeasured),
    row('Loaded on demand', lazy),
    row('Total', measured),
    '',
    '| Largest files | Raw KiB | gzip KiB |',
    '|---|---:|---:|',
    ...[...measured]
      .sort((left, right) => right.raw - left.raw)
      .slice(0, 8)
      .map(
        (asset) =>
          `| ${asset.path}${initial.has(asset.path) ? ' (initial)' : ''} | ${formatKibibytes(asset.raw)} | ${formatKibibytes(asset.gzip)} |`,
      ),
  ].join('\n'),
);
