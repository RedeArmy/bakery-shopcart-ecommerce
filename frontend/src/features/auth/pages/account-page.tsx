import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Navigate } from 'react-router-dom';
import { errorMessage } from '../../../shared/api';
import { auth, isGuestSession, useSession } from '../../../shared/auth';
import { Button } from '../../../shared/ui/button';
import { TextField } from '../../../shared/ui/fields';
import { Card, Eyebrow } from '../../../shared/ui/layout-kit';
import { FormAlert, SubmitButton, fieldError } from '../components/auth-layout';
import { PersonalData } from '../components/personal-data';
import { changeSchema } from '../model/schemas';
import type { ChangeValues } from '../model/schemas';

function ChangePassword() {
  const { t } = useTranslation();
  const [done, setDone] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    reset,
    formState: { errors, isSubmitting },
  } = useForm<ChangeValues>({
    resolver: zodResolver(changeSchema),
    defaultValues: { currentPassword: '', password: '' },
  });

  const onSubmit = handleSubmit(async (values) => {
    setDone(false);
    setFormError(null);
    try {
      await auth.changePassword(values.currentPassword, values.password);
      reset();
      setDone(true);
    } catch (error) {
      setFormError(errorMessage(error));
    }
  });

  return (
    <Card className="space-y-5">
      <h2 className="text-2xl text-stone-900">{t('account.changeTitle')}</h2>
      <form onSubmit={(event) => void onSubmit(event)} noValidate className="space-y-5">
        <TextField
          label={t('account.currentPassword')}
          type="password"
          autoComplete="current-password"
          error={fieldError(t, errors.currentPassword?.message)}
          {...register('currentPassword')}
        />
        <TextField
          label={t('account.newPassword')}
          type="password"
          autoComplete="new-password"
          hint={t('auth.passwordHint')}
          error={fieldError(t, errors.password?.message)}
          {...register('password')}
        />
        <FormAlert message={formError} />
        {done ? <output className="block">{t('account.changeDone')}</output> : null}
        <SubmitButton submitting={isSubmitting} label={t('account.save')} />
      </form>
    </Card>
  );
}

/** Los datos de la cuenta propia: el estado del correo y el cambio de contraseña. */
export function AccountPage() {
  const { t } = useTranslation();
  const session = useSession();
  const resend = useMutation({ mutationFn: () => auth.resendVerification() });
  // Un invitado no tiene contraseña que cambiar: primero crea su cuenta
  if (isGuestSession(session)) return <Navigate to="/register" replace />;
  const user = session.user;

  return (
    <div className="mx-auto max-w-xl space-y-6">
      <header>
        <Eyebrow>{t('auth.eyebrow')}</Eyebrow>
        <h1 className="mt-1 text-4xl text-stone-900">{t('account.title')}</h1>
        <p className="mt-2 text-stone-600">{user?.email}</p>
      </header>
      {user?.emailVerified === false ? (
        <Card className="space-y-3">
          <p>{t('account.unverified')}</p>
          {resend.isSuccess ? (
            <output className="block">{t('account.resendDone')}</output>
          ) : (
            <Button
              variant="ghost"
              loading={resend.isPending}
              onClick={() => {
                resend.mutate();
              }}
            >
              {t('account.resend')}
            </Button>
          )}
          {resend.isError ? <FormAlert message={errorMessage(resend.error)} /> : null}
        </Card>
      ) : null}
      <ChangePassword />
      {user?.role === 'Customer' ? <PersonalData /> : null}
    </div>
  );
}
