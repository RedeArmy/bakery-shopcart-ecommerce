import { zodResolver } from '@hookform/resolvers/zod';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../../shared/api';
import { auth } from '../../../shared/auth';
import { TextField } from '../../../shared/ui/fields';
import { AuthLayout, FormAlert, SubmitButton, fieldError } from '../components/auth-layout';
import { forgotSchema } from '../model/schemas';
import type { ForgotValues } from '../model/schemas';

/** Pide el enlace para elegir una contraseña nueva. La respuesta no dice si el correo tiene cuenta. */
export function ForgotPasswordPage() {
  const { t } = useTranslation();
  const [sent, setSent] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<ForgotValues>({ resolver: zodResolver(forgotSchema), defaultValues: { email: '' } });

  const onSubmit = handleSubmit(async ({ email }) => {
    setFormError(null);
    try {
      await auth.forgotPassword(email);
      setSent(true);
    } catch (error) {
      setFormError(errorMessage(error));
    }
  });

  return (
    <AuthLayout
      title={t('account.forgotTitle')}
      subtitle={t('account.forgotSubtitle')}
      question={t('auth.hasAccount')}
      switchLabel={t('auth.signInTitle')}
      switchTo="/login"
      switchState={null}
    >
      {sent ? (
        <output className="block">{t('account.forgotSent')}</output>
      ) : (
        <form onSubmit={(event) => void onSubmit(event)} noValidate className="space-y-5">
          <TextField
            label={t('auth.email')}
            type="email"
            autoComplete="email"
            error={fieldError(t, errors.email?.message)}
            {...register('email')}
          />
          <FormAlert message={formError} />
          <SubmitButton submitting={isSubmitting} label={t('account.forgotSubmit')} />
        </form>
      )}
    </AuthLayout>
  );
}
