import { mkdtemp, readdir, rm, utimes, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { createLocalDiskStorage } from '../../src/platform/storage/local-disk-storage.js';
import { sweepOrphanFiles } from '../../src/platform/storage/orphan-sweep.js';

const NOW = new Date('2026-12-25T12:00:00.000Z');
const YESTERDAY_AND_MORE = new Date('2026-12-23T12:00:00.000Z');
const key = (index: number): string => `00000000-0000-4000-8000-${String(index).padStart(12, '0')}`;

describe('orphan proof sweep', () => {
  let directory: string;

  beforeEach(async () => {
    directory = await mkdtemp(join(tmpdir(), 'shopcart-sweep-'));
  });

  afterEach(async () => {
    await rm(directory, { recursive: true, force: true });
  });

  async function store(name: string, savedAt: Date): Promise<void> {
    await writeFile(join(directory, name), 'x');
    await utimes(join(directory, name), savedAt, savedAt);
  }

  const sweep = (unreferenced: (keys: readonly string[]) => string[]) =>
    sweepOrphanFiles({
      storage: createLocalDiskStorage(directory),
      findUnreferenced: (keys) => Promise.resolve(unreferenced(keys)),
      now: NOW,
    });

  it('removes only the old files that no payment uses', async () => {
    await store(key(1), YESTERDAY_AND_MORE);
    await store(key(2), YESTERDAY_AND_MORE);
    await store(key(3), NOW);
    await store('notes.txt', YESTERDAY_AND_MORE);
    const asked: string[] = [];

    const result = await sweep((keys) => {
      asked.push(...keys);
      return [key(2)];
    });

    expect(asked.sort()).toEqual([key(1), key(2)]);
    expect(result).toEqual({ outcome: 'Ran', orphanFiles: 1, removedFiles: 1 });
    expect((await readdir(directory)).sort()).toEqual([key(1), key(3), 'notes.txt']);
  });

  it('removes nothing and asks for attention when too many files have no record', async () => {
    await Promise.all(
      Array.from({ length: 26 }, (_, index) => store(key(index), YESTERDAY_AND_MORE)),
    );

    const result = await sweep((keys) => [...keys]);

    expect(result).toMatchObject({ orphanFiles: 26, removedFiles: 0 });
    expect(result.alert).toContain('nothing was removed');
    expect(await readdir(directory)).toHaveLength(26);
  });

  it('asks the database in batches', async () => {
    await Promise.all(
      Array.from({ length: 501 }, (_, index) => store(key(index), YESTERDAY_AND_MORE)),
    );
    const batches: number[] = [];

    await sweep((keys) => {
      batches.push(keys.length);
      return [];
    });

    expect(batches).toEqual([500, 1]);
  });

  it('does nothing when no proof was ever stored', async () => {
    await rm(directory, { recursive: true });

    expect(await sweep((keys) => [...keys])).toEqual({
      outcome: 'Ran',
      orphanFiles: 0,
      removedFiles: 0,
    });
  });
});
