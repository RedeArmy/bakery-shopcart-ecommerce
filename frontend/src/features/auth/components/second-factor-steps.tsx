import { zodResolver } from '@hookform/resolvers/zod';
import { useCallback, useEffect, useRef, useState } from 'react';
import { useForm } from 'react-hook-form';
import type { UseFormRegisterReturn } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { ApiError, errorMessage } from '../../../shared/api';
import { auth } from '../../../shared/auth';
import type { SessionUser } from '../../../shared/auth';
import { Button } from '../../../shared/ui/button';
import { TextField } from '../../../shared/ui/fields';
import { secondFactorCodeSchema } from '../model/schemas';
import type { SecondFactorCodeValues } from '../model/schemas';
import { FormAlert, SubmitButton, fieldError } from './auth-layout';

interface StepProps {
  challengeToken: string;
  /** Con la sesión ya abierta */
  onDone: (user: SessionUser) => void;
  /** El desafío venció o no sirve: hay que empezar de nuevo con la contraseña */
  onExpired: () => void;
}

/** Lo que se hace con un error de este paso: si el desafío venció se vuelve a empezar, y si no se muestra el motivo. */
function useStepError(onExpired: () => void) {
  const [message, setMessage] = useState<string | null>(null);
  const fail = useCallback(
    (error: unknown): void => {
      if (error instanceof ApiError && error.code === 'CHALLENGE_INVALID') {
        onExpired();
        return;
      }
      setMessage(errorMessage(error));
    },
    [onExpired],
  );
  return {
    message,
    fail,
    clear: () => {
      setMessage(null);
    },
  };
}

function CodeField({
  label,
  hint,
  error,
  registration,
}: Readonly<{
  label: string;
  hint?: string;
  error: string | undefined;
  registration: UseFormRegisterReturn;
}>) {
  return (
    <TextField
      label={label}
      {...(hint === undefined ? {} : { hint })}
      autoComplete="one-time-code"
      autoCapitalize="characters"
      spellCheck={false}
      error={error}
      {...registration}
    />
  );
}

/** El segundo paso de quien ya tiene el segundo factor: un código de la aplicación o uno de recuperación. */
export function VerifyStep({ challengeToken, onDone, onExpired }: Readonly<StepProps>) {
  const { t } = useTranslation();
  const { message, fail, clear } = useStepError(onExpired);
  const form = useForm<SecondFactorCodeValues>({
    resolver: zodResolver(secondFactorCodeSchema),
    defaultValues: { code: '' },
  });
  const { errors, isSubmitting } = form.formState;

  const submit = form.handleSubmit(async ({ code }) => {
    clear();
    try {
      onDone(await auth.verifySecondFactor(challengeToken, code));
    } catch (error) {
      fail(error);
    }
  });

  return (
    <form onSubmit={(event) => void submit(event)} noValidate className="space-y-5">
      <CodeField
        label={t('auth.secondFactor.codeLabel')}
        hint={t('auth.secondFactor.verifyHint')}
        error={fieldError(t, errors.code?.message)}
        registration={form.register('code')}
      />
      <FormAlert message={message} />
      <SubmitButton submitting={isSubmitting} label={t('auth.secondFactor.verifySubmit')} />
      <Button type="button" variant="ghost" className="w-full" onClick={onExpired}>
        {t('auth.secondFactor.back')}
      </Button>
    </form>
  );
}

/** Agrupa la clave de cuatro en cuatro para copiarla a mano sin perder el sitio. */
const grouped = (secret: string): string => secret.replace(/(.{4})(?=.)/g, '$1 ');

function RecoveryCodes({
  codes,
  onContinue,
}: Readonly<{ codes: readonly string[]; onContinue: () => void }>) {
  const { t } = useTranslation();
  const [copied, setCopied] = useState(false);
  const copy = (): void => {
    void navigator.clipboard.writeText(codes.join('\n')).then(() => {
      setCopied(true);
    });
  };
  return (
    <div className="space-y-5">
      <header>
        <h2 className="text-2xl text-stone-900">{t('auth.secondFactor.recoveryTitle')}</h2>
        <p className="mt-2 text-stone-600">{t('auth.secondFactor.recoverySubtitle')}</p>
      </header>
      <ul className="grid grid-cols-2 gap-2 rounded-control border-2 border-stone-900 bg-butter p-4 font-mono text-sm">
        {codes.map((code) => (
          <li key={code}>{code}</li>
        ))}
      </ul>
      <div className="flex flex-col gap-3 sm:flex-row">
        <Button type="button" variant="secondary" onClick={copy} className="flex-1">
          {copied ? t('auth.secondFactor.recoveryCopied') : t('auth.secondFactor.recoveryCopy')}
        </Button>
        <Button type="button" onClick={onContinue} className="flex-1">
          {t('auth.secondFactor.recoveryDone')}
        </Button>
      </div>
    </div>
  );
}

/**
 * La activación del segundo factor de una cuenta del personal que aún no lo tiene: muestra la clave, confirma con el primer código y,
 * antes de abrir la sesión, entrega los códigos de recuperación (que no vuelven a mostrarse).
 */
export function SetupStep({ challengeToken, onDone, onExpired }: Readonly<StepProps>) {
  const { t } = useTranslation();
  const { message, fail, clear } = useStepError(onExpired);
  const [setup, setSetup] = useState<{ secret: string; provisioningUri: string } | null>(null);
  const [enrolled, setEnrolled] = useState<Awaited<
    ReturnType<typeof auth.confirmSecondFactorSetup>
  > | null>(null);
  // Cada petición reemplaza el secreto que no se confirmó: pedirlo dos veces (el modo estricto repite el efecto) dejaría una clave que no es la que se ve
  const requested = useRef(false);
  const form = useForm<SecondFactorCodeValues>({
    resolver: zodResolver(secondFactorCodeSchema),
    defaultValues: { code: '' },
  });
  const { errors, isSubmitting } = form.formState;

  useEffect(() => {
    if (requested.current) return;
    requested.current = true;
    auth.startSecondFactorSetup(challengeToken).then(setSetup, fail);
  }, [challengeToken, fail]);

  const submit = form.handleSubmit(async ({ code }) => {
    clear();
    try {
      setEnrolled(await auth.confirmSecondFactorSetup(challengeToken, code));
    } catch (error) {
      fail(error);
    }
  });

  if (enrolled !== null) {
    return (
      <RecoveryCodes
        codes={enrolled.recoveryCodes}
        onContinue={() => {
          onDone(enrolled.open());
        }}
      />
    );
  }

  if (setup === null) {
    return message === null ? (
      <p role="status" className="text-stone-600">
        {t('auth.secondFactor.preparing')}
      </p>
    ) : (
      <FormAlert message={message} />
    );
  }

  return (
    <form onSubmit={(event) => void submit(event)} noValidate className="space-y-5">
      <p className="text-stone-700">{t('auth.secondFactor.setupStepApp')}</p>
      <a
        href={setup.provisioningUri}
        className="inline-block text-accent underline"
        aria-label={t('auth.secondFactor.setupOpen')}
      >
        {t('auth.secondFactor.setupOpen')}
      </a>
      <div>
        <p className="text-sm text-stone-600">{t('auth.secondFactor.setupSecretLabel')}</p>
        <p
          data-testid="second-factor-secret"
          className="mt-1 select-all rounded-control border-2 border-stone-900 bg-butter px-3 py-2 font-mono text-base"
        >
          {grouped(setup.secret)}
        </p>
      </div>
      <p className="text-stone-700">{t('auth.secondFactor.setupStepCode')}</p>
      <CodeField
        label={t('auth.secondFactor.codeLabel')}
        error={fieldError(t, errors.code?.message)}
        registration={form.register('code')}
      />
      <FormAlert message={message} />
      <SubmitButton submitting={isSubmitting} label={t('auth.secondFactor.setupSubmit')} />
    </form>
  );
}
