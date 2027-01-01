import { zodResolver } from '@hookform/resolvers/zod';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { useLocation } from 'react-router-dom';
import { errorMessage } from '../../../shared/api';
import { auth } from '../../../shared/auth';
import { TextField } from '../../../shared/ui/fields';
import { AuthLayout, FormAlert, SubmitButton, fieldError } from '../components/auth-layout';
import { linkToken } from '../model/link-token';
import { resetSchema } from '../model/schemas';
import type { ResetValues } from '../model/schemas';

/** La contraseña nueva de quien llegó con el enlace del correo. */
export function ResetPasswordPage() {
  const { t } = useTranslation();
  const token = linkToken(useLocation().hash);
  const [done, setDone] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<ResetValues>({ resolver: zodResolver(resetSchema), defaultValues: { password: '' } });

  const onSubmit = handleSubmit(async ({ password }) => {
    setFormError(null);
    try {
      await auth.resetPassword(token, password);
      setDone(true);
    } catch (error) {
      setFormError(errorMessage(error));
    }
  });

  let content = (
    <form onSubmit={(event) => void onSubmit(event)} noValidate className="space-y-5">
      <TextField
        label={t('account.newPassword')}
        type="password"
        autoComplete="new-password"
        hint={t('auth.passwordHint')}
        error={fieldError(t, errors.password?.message)}
        {...register('password')}
      />
      <FormAlert message={formError} />
      <SubmitButton submitting={isSubmitting} label={t('account.save')} />
    </form>
  );
  if (token === '') content = <FormAlert message={t('errors.codes.INVALID_TOKEN')} />;
  if (done) content = <output className="block">{t('account.resetDone')}</output>;

  return (
    <AuthLayout
      title={t('account.resetTitle')}
      subtitle={t('account.resetSubtitle')}
      question={done ? t('auth.hasAccount') : t('account.linkProblem')}
      switchLabel={done ? t('auth.signInTitle') : t('account.forgotSubmit')}
      switchTo={done ? '/login' : '/forgot-password'}
      switchState={null}
    >
      {content}
    </AuthLayout>
  );
}
