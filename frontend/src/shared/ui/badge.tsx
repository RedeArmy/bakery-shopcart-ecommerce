import type { ReactNode } from 'react';

type Tone = 'neutral' | 'accent' | 'warning' | 'danger' | 'success';

// El color solo refuerza el significado; el texto de la insignia siempre lo dice con palabras
const TONES: Record<Tone, string> = {
  neutral: 'border-stone-300 bg-stone-100 text-stone-800',
  accent: 'border-accent bg-accent-soft text-accent-strong',
  warning: 'border-amber-700 bg-butter text-amber-950',
  danger: 'border-red-800 bg-red-100 text-red-900',
  success: 'border-emerald-800 bg-pistachio text-emerald-950',
};

export function Badge({
  tone = 'neutral',
  children,
}: Readonly<{ tone?: Tone; children: ReactNode }>) {
  return (
    <span
      className={`inline-flex items-center rounded-full border px-2.5 py-0.5 text-[0.6875rem] font-semibold uppercase tracking-wider ${TONES[tone]}`}
    >
      {children}
    </span>
  );
}
