import { zodResolver } from '@hookform/resolvers/zod';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, Navigate, useLocation, useNavigate } from 'react-router-dom';
import { ApiError, errorMessage } from '../../../shared/api';
import { auth, hasAccount, useSession } from '../../../shared/auth';
import type { SessionUser } from '../../../shared/auth';
import { AuthLayout, FormAlert, SubmitButton, fieldError } from '../components/auth-layout';
import { SetupStep, VerifyStep } from '../components/second-factor-steps';
import { TextField } from '../../../shared/ui/fields';
import { loginSchema } from '../model/schemas';
import type { LoginValues } from '../model/schemas';
import { redirectTarget } from '../model/sign-in-redirect';

/** Texto del error de inicio de sesión; si la cuenta está bloqueada dice hasta cuándo. */
function signInError(
  error: unknown,
  t: (key: string, options?: Record<string, unknown>) => string,
): string {
  if (error instanceof ApiError && error.code === 'ACCOUNT_LOCKED') {
    const until = (error.details as { lockedUntil?: unknown } | undefined)?.lockedUntil;
    if (typeof until === 'string') {
      const time = new Intl.DateTimeFormat('es-GT', { hour: '2-digit', minute: '2-digit' }).format(
        new Date(until),
      );
      return t('auth.lockedUntil', { time });
    }
  }
  return errorMessage(error);
}

/** En qué paso del inicio de sesión va quien entra: la contraseña y, para el personal, el segundo factor. */
type Step =
  | { kind: 'password' }
  | { kind: 'verify'; challengeToken: string }
  | { kind: 'setup'; challengeToken: string };

export function LoginPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const location = useLocation();
  const session = useSession();
  const [formError, setFormError] = useState<string | null>(null);
  const [step, setStep] = useState<Step>({ kind: 'password' });
  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<LoginValues>({
    resolver: zodResolver(loginSchema),
    defaultValues: { email: '', password: '' },
  });

  const arrival: unknown = location.state;
  const target = redirectTarget(arrival, session.user?.role);
  // Un invitado tiene sesión pero no cuenta: puede entrar o crear una cuenta desde aquí
  if (hasAccount(session)) return <Navigate to={target} replace />;

  // El personal entra a su panel y no a la tienda: el destino depende del rol de quien acaba de entrar
  const enter = (user: SessionUser): void => {
    void navigate(redirectTarget(arrival, user.role), { replace: true });
  };

  const onSubmit = handleSubmit(async (values) => {
    setFormError(null);
    try {
      const result = await auth.login(values.email, values.password);
      if (result.kind === 'session') {
        enter(result.user);
        return;
      }
      const { step: next, challengeToken } = result.challenge;
      setStep({ kind: next === 'verify' ? 'verify' : 'setup', challengeToken });
    } catch (error) {
      setFormError(signInError(error, t));
    }
  });

  const restart = (): void => {
    setStep({ kind: 'password' });
    setFormError(t('errors.codes.CHALLENGE_INVALID'));
  };

  if (step.kind !== 'password') {
    const verifying = step.kind === 'verify';
    return (
      <AuthLayout
        title={t(verifying ? 'auth.secondFactor.verifyTitle' : 'auth.secondFactor.setupTitle')}
        subtitle={t(
          verifying ? 'auth.secondFactor.verifySubtitle' : 'auth.secondFactor.setupSubtitle',
        )}
        question={t('auth.noAccount')}
        switchLabel={t('auth.registerTitle')}
        switchTo="/register"
        switchState={arrival}
      >
        {verifying ? (
          <VerifyStep challengeToken={step.challengeToken} onDone={enter} onExpired={restart} />
        ) : (
          <SetupStep challengeToken={step.challengeToken} onDone={enter} onExpired={restart} />
        )}
      </AuthLayout>
    );
  }

  return (
    <AuthLayout
      title={t('auth.signInTitle')}
      subtitle={t('auth.signInSubtitle')}
      question={t('auth.noAccount')}
      switchLabel={t('auth.registerTitle')}
      switchTo="/register"
      switchState={arrival}
    >
      <form onSubmit={(event) => void onSubmit(event)} noValidate className="space-y-5">
        <TextField
          label={t('auth.email')}
          type="email"
          autoComplete="email"
          error={fieldError(t, errors.email?.message)}
          {...register('email')}
        />
        <TextField
          label={t('auth.credentialLabel')}
          type="password"
          autoComplete="current-password"
          error={fieldError(t, errors.password?.message)}
          {...register('password')}
        />
        <Link to="/forgot-password" className="block text-sm text-accent hover:underline">
          {t('account.forgotLink')}
        </Link>
        <FormAlert message={formError} />
        <SubmitButton submitting={isSubmitting} label={t('auth.signInSubmit')} />
      </form>
    </AuthLayout>
  );
}
