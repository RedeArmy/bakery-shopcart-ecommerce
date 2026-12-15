import { describe, expect, it } from 'vitest';
import { formatMilliseconds, percentile, summarise } from '../lib/latency-stats.js';

describe('percentile', () => {
  const hundred = Array.from({ length: 100 }, (_, index) => index + 1);

  it('uses the nearest rank method', () => {
    expect(percentile(hundred, 50)).toBe(50);
    expect(percentile(hundred, 95)).toBe(95);
    expect(percentile(hundred, 99)).toBe(99);
    expect(percentile(hundred, 100)).toBe(100);
  });

  it('does not depend on the order of the samples', () => {
    expect(percentile([5, 1, 4, 2, 3], 50)).toBe(3);
  });

  it('returns the only sample for any percentile', () => {
    expect(percentile([42], 1)).toBe(42);
    expect(percentile([42], 99)).toBe(42);
  });

  it('rejects an empty list and a percentile out of range', () => {
    expect(() => percentile([], 50)).toThrow(/no samples/i);
    expect(() => percentile([1], 0)).toThrow(/between 1 and 100/);
    expect(() => percentile([1], 101)).toThrow(/between 1 and 100/);
  });

  it('does not modify the list it receives', () => {
    const samples = [3, 1, 2];
    percentile(samples, 50);
    expect(samples).toEqual([3, 1, 2]);
  });
});

describe('summarise', () => {
  it('describes a list of samples', () => {
    const summary = summarise([10, 20, 30, 40, 50, 60, 70, 80, 90, 100]);
    expect(summary).toEqual({
      count: 10,
      min: 10,
      mean: 55,
      p50: 50,
      p95: 100,
      p99: 100,
      max: 100,
    });
  });

  it('keeps a slow outlier visible in the tail and out of the median', () => {
    const samples = [...Array.from({ length: 99 }, () => 5), 900];
    const summary = summarise(samples);
    expect(summary.p50).toBe(5);
    expect(summary.p99).toBe(5);
    expect(summary.max).toBe(900);
  });
});

describe('formatMilliseconds', () => {
  it('shows two decimals below ten milliseconds and one decimal below a hundred', () => {
    expect(formatMilliseconds(1.2345)).toBe('1.23');
    expect(formatMilliseconds(12.345)).toBe('12.3');
  });

  it('rounds to whole milliseconds from a hundred up', () => {
    expect(formatMilliseconds(123.6)).toBe('124');
    expect(formatMilliseconds(2048.2)).toBe('2048');
  });
});
