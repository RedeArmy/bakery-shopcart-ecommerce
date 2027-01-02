import { forwardRef } from 'react';
import type { InputHTMLAttributes } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { CheckboxField } from '../ui/fields';

/** La casilla de aceptación y el enlace para leer antes de marcarla, en otra pestaña para no perder lo escrito. */
export const TermsCheckbox = forwardRef<
  HTMLInputElement,
  Omit<InputHTMLAttributes<HTMLInputElement>, 'type' | 'id'> & { error?: string | undefined }
>(function TermsCheckbox({ error, ...rest }, ref) {
  const { t } = useTranslation();
  return (
    <div className="space-y-1">
      <CheckboxField ref={ref} label={t('legal.accept')} {...rest} />
      <Link to="/legal/terms" target="_blank" className="text-sm text-accent underline">
        {t('legal.read')}
      </Link>
      {error === undefined ? null : (
        <p role="alert" className="text-sm text-red-800">
          {error}
        </p>
      )}
    </div>
  );
});
