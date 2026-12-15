/* cspell:disable */
import type { SVGProps } from 'react';

// Ilustraciones planas con contorno de tinta, hechas a mano en SVG. Sustituyen a la foto mientras el producto no la
// tiene, así el catálogo luce completo desde el primer día. Son decorativas: el nombre del producto lo dice el texto.

export type TreatKind = 'cake' | 'cupcake' | 'cookie' | 'bread' | 'pie';

const INK = 'var(--color-stone-900)'; // spelling-ignore
const STROKE = {
  stroke: INK,
  strokeWidth: 3,
  strokeLinejoin: 'round',
  strokeLinecap: 'round',
} as const;

function Frame({ children, ...rest }: Readonly<SVGProps<SVGSVGElement>>) {
  return (
    <svg viewBox="0 0 200 200" fill="none" aria-hidden="true" focusable="false" {...rest}>
      {children}
    </svg>
  );
}

function Cake(props: Readonly<SVGProps<SVGSVGElement>>) {
  return (
    <Frame {...props}>
      <ellipse cx="100" cy="168" rx="70" ry="9" fill={INK} opacity="0.12" />
      <path d="M40 112h120v50a8 8 0 0 1-8 8H48a8 8 0 0 1-8-8z" fill="#f6cfc7" {...STROKE} />
      <path d="M52 78h96v34H52z" fill="#fffdf7" {...STROKE} />
      <path
        d="M52 78a12 12 0 0 1 24 0 12 12 0 0 1 24 0 12 12 0 0 1 24 0 12 12 0 0 1 24 0"
        fill="#9f1239"
        {...STROKE}
      />
      <path
        d="M40 112c8 12 16 12 20 0 4 12 12 12 20 0 4 12 12 12 20 0 4 12 12 12 20 0 4 12 12 12 20 0"
        fill="#fffdf7"
        {...STROKE}
      />
      <path d="M100 78V54" {...STROKE} />
      <path d="M100 54c-6-8 0-16 0-16s6 8 0 16z" fill="#f8de92" {...STROKE} />
      <circle cx="70" cy="140" r="4" fill="#9f1239" />
      <circle cx="100" cy="148" r="4" fill="#9f1239" />
      <circle cx="130" cy="140" r="4" fill="#9f1239" />
    </Frame>
  );
}

function Cupcake(props: Readonly<SVGProps<SVGSVGElement>>) {
  return (
    <Frame {...props}>
      <ellipse cx="100" cy="172" rx="52" ry="7" fill={INK} opacity="0.12" />
      <path d="M58 106h84l-12 62H70z" fill="#d7e4c0" {...STROKE} />
      <path d="M78 108l6 58M100 108v58M122 108l-6 58" {...STROKE} />
      <path
        d="M54 106c-8-20 10-30 24-30 0-20 28-32 44-12 20-2 30 18 24 42z"
        fill="#f6cfc7"
        {...STROKE}
      />
      <path d="M72 94c10 6 22 6 30 0M104 88c8 6 18 6 24 0" {...STROKE} />
      <circle cx="100" cy="52" r="11" fill="#9f1239" {...STROKE} />
      <path d="M100 41c2-8 8-10 12-10" {...STROKE} />
    </Frame>
  );
}

function Cookie(props: Readonly<SVGProps<SVGSVGElement>>) {
  return (
    <Frame {...props}>
      <ellipse cx="100" cy="170" rx="60" ry="8" fill={INK} opacity="0.12" />
      <circle cx="100" cy="100" r="62" fill="#e8c593" {...STROKE} />
      <path d="M52 78c10-6 14-14 18-24M148 126c-10 6-14 14-18 24" opacity="0.5" {...STROKE} />
      <g fill="#33281f">
        <ellipse cx="78" cy="82" rx="8" ry="6" />
        <ellipse cx="122" cy="76" rx="7" ry="6" />
        <ellipse cx="108" cy="110" rx="9" ry="7" />
        <ellipse cx="74" cy="122" rx="7" ry="6" />
        <ellipse cx="132" cy="130" rx="7" ry="5" />
      </g>
      <path d="M96 62l6 4M140 100l5 4M92 142l6-3" {...STROKE} strokeWidth={2.5} />
    </Frame>
  );
}

function Bread(props: Readonly<SVGProps<SVGSVGElement>>) {
  return (
    <Frame {...props}>
      <ellipse cx="100" cy="164" rx="70" ry="8" fill={INK} opacity="0.12" />
      <path
        d="M34 120c0-34 28-58 66-58s66 24 66 58c0 14-10 40-66 40S34 134 34 120z"
        fill="#e8c593"
        {...STROKE}
      />
      <path d="M64 86c6 14 8 30 4 48M100 78c4 18 4 38 0 58M136 86c-6 14-8 30-4 48" {...STROKE} />
      <path d="M56 100c14-10 28-14 44-14s30 4 44 14" opacity="0.4" {...STROKE} />
    </Frame>
  );
}

function Pie(props: Readonly<SVGProps<SVGSVGElement>>) {
  return (
    <Frame {...props}>
      <ellipse cx="100" cy="170" rx="68" ry="8" fill={INK} opacity="0.12" />
      <path d="M30 108h140l-16 54a8 8 0 0 1-8 6H54a8 8 0 0 1-8-6z" fill="#e8c593" {...STROKE} />
      <ellipse cx="100" cy="108" rx="70" ry="22" fill="#f6cfc7" {...STROKE} />
      <ellipse cx="100" cy="106" rx="52" ry="14" fill="#9f1239" {...STROKE} />
      <circle cx="80" cy="102" r="6" fill="#fffdf7" opacity="0.7" />
      <circle cx="104" cy="108" r="6" fill="#fffdf7" opacity="0.7" />
      <circle cx="124" cy="101" r="5" fill="#fffdf7" opacity="0.7" />
      <path d="M64 60c8-10 20-10 24-2M118 56c8-8 18-6 22 2" {...STROKE} />
    </Frame>
  );
}

const KINDS: Record<TreatKind, (props: Readonly<SVGProps<SVGSVGElement>>) => React.JSX.Element> = {
  cake: Cake,
  cupcake: Cupcake,
  cookie: Cookie,
  bread: Bread,
  pie: Pie,
};

/** Elige la ilustración que mejor describe el producto a partir de su nombre y categoría. */
export function treatKind(...texts: (string | null | undefined)[]): TreatKind {
  const text = texts
    .filter((item): item is string => typeof item === 'string')
    .join(' ')
    .normalize('NFD') // spelling-ignore
    .replace(/[̀-ͯ]/g, '')
    .toLowerCase();
  if (/cupcake|muffin/.test(text)) return 'cupcake';
  if (/galleta|cookie|brownie|alfajor/.test(text)) return 'cookie';
  if (/pan\b|pan dulce|croissant|concha|donut|dona/.test(text)) return 'bread';
  if (/cheesecake|tarta|pie\b|flan|postre/.test(text)) return 'pie';
  return 'cake';
}

export function Treat({ kind, ...rest }: Readonly<{ kind: TreatKind } & SVGProps<SVGSVGElement>>) {
  const Component = KINDS[kind];
  return <Component {...rest} />;
}

/** Composición de la portada: pastel, cupcake y galleta sobre un arco, con una estrella de «hecho a mano». */
export function HeroIllustration(props: Readonly<SVGProps<SVGSVGElement>>) {
  return (
    <svg viewBox="0 0 420 420" fill="none" aria-hidden="true" focusable="false" {...props}>
      <path d="M40 420V190a170 170 0 0 1 340 0v230z" fill="#f6cfc7" {...STROKE} />
      <path d="M72 420V196a138 138 0 0 1 276 0v224z" fill="#fde8ea" {...STROKE} strokeWidth={2} />
      <g transform="translate(70 130) scale(1.4)">
        <Cake width={200} height={200} />
      </g>
      <g transform="translate(-4 252) scale(0.7)">
        <Cupcake width={200} height={200} />
      </g>
      <g transform="translate(290 262) scale(0.6)">
        <Cookie width={200} height={200} />
      </g>
      <g>
        <circle cx="338" cy="84" r="46" fill="#f8de92" {...STROKE} />
        <circle cx="338" cy="84" r="36" stroke={INK} strokeWidth="1.5" strokeDasharray="3 4" />
        <path
          d="M338 62l6.6 13.4 14.8 2.1-10.7 10.4 2.5 14.7-13.2-7-13.2 7 2.5-14.7-10.7-10.4 14.8-2.1z"
          fill="#9f1239"
          {...STROKE}
          strokeWidth={2}
        />
      </g>
    </svg>
  );
}
