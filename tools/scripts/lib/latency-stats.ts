export interface LatencySummary {
  count: number;
  min: number;
  mean: number;
  p50: number;
  p95: number;
  p99: number;
  max: number;
}

/** Percentil por rango más cercano: el valor que deja por debajo al menos el porcentaje pedido de las muestras. */
export function percentile(samples: readonly number[], percent: number): number {
  if (samples.length === 0) throw new Error('There are no samples to take a percentile of.');
  if (percent < 1 || percent > 100) throw new Error('The percentile must be between 1 and 100.');
  const sorted = [...samples].sort((left, right) => left - right);
  const rank = Math.ceil((percent / 100) * sorted.length);
  return sorted[rank - 1] as number;
}

export function summarise(samples: readonly number[]): LatencySummary {
  const total = samples.reduce((sum, value) => sum + value, 0);
  return {
    count: samples.length,
    min: Math.min(...samples),
    mean: total / samples.length,
    p50: percentile(samples, 50),
    p95: percentile(samples, 95),
    p99: percentile(samples, 99),
    max: Math.max(...samples),
  };
}

/** Milisegundos con la precisión que importa a cada escala: más decimales cuanto más rápida la respuesta. */
export function formatMilliseconds(value: number): string {
  if (value < 10) return value.toFixed(2);
  if (value < 100) return value.toFixed(1);
  return value.toFixed(0);
}
