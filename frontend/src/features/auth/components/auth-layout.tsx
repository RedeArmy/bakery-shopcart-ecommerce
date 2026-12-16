import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { BrandMark } from '../../../shared/ui/brand-mark';
import { Button } from '../../../shared/ui/button';
import { Card, Eyebrow } from '../../../shared/ui/layout-kit';

/** Marco común de iniciar sesión y crear cuenta: título, formulario y el enlace a la otra pantalla. */
export function AuthLayout({
  title,
  subtitle,
  question,
  switchLabel,
  switchTo,
  switchState,
  children,
}: Readonly<{
  title: string;
  subtitle: string;
  question: string;
  switchLabel: string;
  switchTo: string;
  switchState: unknown;
  children: ReactNode;
}>) {
  const { t } = useTranslation();
  return (
    <div className="mx-auto grid max-w-4xl items-center gap-10 md:grid-cols-[1fr_1.1fr]">
      {/* El emblema, como en la portada; el nombre ya está escrito en el anillo, así que no lleva texto alternativo */}
      <div
        aria-hidden="true"
        className="relative hidden aspect-square place-items-center rounded-card border-2 border-stone-900 bg-blush md:grid"
      >
        <BrandMark variant="emblem" className="size-4/5" />
      </div>
      <Card className="space-y-6">
        <header>
          <Eyebrow>{t('auth.eyebrow')}</Eyebrow>
          <h1 className="mt-1 text-4xl text-stone-900">{title}</h1>
          <p className="mt-2 text-stone-600">{subtitle}</p>
        </header>
        {children}
        <p className="text-sm text-stone-600">
          {question}{' '}
          <Link to={switchTo} state={switchState} className="text-accent hover:underline">
            {switchLabel}
          </Link>
        </p>
      </Card>
    </div>
  );
}

/** Error del formulario entero (el del servidor), anunciado a los lectores de pantalla. */
export function FormAlert({ message }: Readonly<{ message: string | null }>) {
  if (message === null) return null;
  return (
    <p role="alert" className="rounded-control bg-red-50 px-4 py-3 text-sm text-red-900">
      {message}
    </p>
  );
}

/** Botón de enviar que se bloquea mientras la petición sigue en curso. */
export function SubmitButton({
  submitting,
  label,
}: Readonly<{ submitting: boolean; label: string }>) {
  const { t } = useTranslation();
  return (
    <Button type="submit" loading={submitting} className="w-full">
      {submitting ? t('auth.submitting') : label}
    </Button>
  );
}

/** Traduce el mensaje (una clave de i18n) que dejó el esquema de zod, si lo hay. */
export function fieldError(
  t: (key: string) => string,
  message: string | undefined,
): string | undefined {
  return message === undefined ? undefined : t(message);
}
