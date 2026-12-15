import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';

/** Toldo a rayas con volantes: sirve de fachada bajo el encabezado. Es decorativo. */
export function Awning({ className = '' }: Readonly<{ className?: string }>) {
  return <div aria-hidden="true" className={`awning ${className}`.trim()} />;
}

/** Franja de cuadros blanco y negro, como el piso de una panadería de barrio. Es decorativa. */
export function CheckerStrip({ className = '' }: Readonly<{ className?: string }>) {
  return <div aria-hidden="true" className={`checker h-5 ${className}`.trim()} />;
}

/** Rótulo pequeño en mayúsculas con letra espaciada que encabeza cada sección. */
export function Eyebrow({
  children,
  className = '',
}: Readonly<{ children: ReactNode; className?: string }>) {
  return (
    <p
      className={`text-xs font-semibold uppercase tracking-[0.2em] text-accent ${className}`.trim()}
    >
      {children}
    </p>
  );
}

/** Título de sección con rótulo opcional y un enlace a la derecha («Ver todo»). */
export function SectionHeading({
  id,
  eyebrow,
  title,
  link,
}: Readonly<{
  id: string;
  eyebrow?: string;
  title: string;
  link?: { to: string; label: string };
}>) {
  return (
    <div className="flex items-end justify-between gap-4">
      <div>
        {eyebrow === undefined ? null : <Eyebrow>{eyebrow}</Eyebrow>}
        <h2 id={id} className="mt-1 text-3xl text-stone-900 md:text-4xl">
          {title}
        </h2>
      </div>
      {link === undefined ? null : (
        <Link
          to={link.to}
          className="shrink-0 border-b-2 border-accent pb-0.5 text-xs font-semibold uppercase tracking-widest text-accent hover:text-accent-strong"
        >
          {link.label}
        </Link>
      )}
    </div>
  );
}

/** Cabecera de una página interior: rótulo, título grande y una línea de apoyo, cerrada con una regla de tinta. */
export function PageHeader({
  eyebrow,
  title,
  subtitle,
}: Readonly<{
  eyebrow?: string;
  title: string;
  subtitle?: string;
}>) {
  return (
    <header className="border-b-2 border-stone-900 pb-6">
      {eyebrow === undefined ? null : <Eyebrow>{eyebrow}</Eyebrow>}
      <h1 className="mt-1 text-4xl text-stone-900 md:text-5xl">{title}</h1>
      {subtitle === undefined ? null : (
        <p className="mt-3 max-w-2xl text-lg text-stone-600">{subtitle}</p>
      )}
    </header>
  );
}

/** Tarjeta de papel con borde de tinta y sombra dura, para formularios y paneles. */
export function Card({
  children,
  className = '',
}: Readonly<{ children: ReactNode; className?: string }>) {
  return (
    <div className={`sticker rounded-card bg-white p-6 md:p-8 ${className}`.trim()}>{children}</div>
  );
}
