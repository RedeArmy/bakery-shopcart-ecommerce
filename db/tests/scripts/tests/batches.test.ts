import { describe, expect, it } from 'vitest';

import { splitBatches } from '../lib/batches.js';
import { inSequence } from '../lib/sequence.js';

describe('splitBatches', () => {
  it('splits on GO lines, whatever the line ending, and drops empty batches', () => {
    expect(splitBatches('\uFEFFSELECT 1;\r\n go \r\n\r\nGO\r\nSELECT 2;\nGo')).toEqual([
      'SELECT 1;',
      'SELECT 2;',
    ]);
  });

  it('keeps GO when it is part of a longer line', () => {
    expect(splitBatches("SELECT 'GOAL'; -- GO")).toEqual(["SELECT 'GOAL'; -- GO"]);
  });
});

describe('inSequence', () => {
  it('runs one task after the other, in order', async () => {
    const seen: number[] = [];

    await inSequence([2, 1], async (value) => {
      await new Promise((resolve) => setTimeout(resolve, value));
      seen.push(value);
    });

    expect(seen).toEqual([2, 1]);
  });
});
