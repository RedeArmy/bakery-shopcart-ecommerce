import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import type { FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router-dom';
import { errorMessage } from '../../../shared/api';
import { auth } from '../../../shared/auth';
import { saveBlob } from '../../../shared/lib/download';
import { Button } from '../../../shared/ui/button';
import { TextField } from '../../../shared/ui/fields';
import { Card } from '../../../shared/ui/layout-kit';
import { FormAlert } from './auth-layout';

function DownloadData() {
  const { t } = useTranslation();
  const download = useMutation({
    mutationFn: () => auth.personalData(),
    onSuccess: (data) => {
      saveBlob(
        new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' }),
        // cspell:disable-next-line
        'mis-datos.json',
      );
    },
  });
  return (
    <div className="space-y-3">
      <p className="text-stone-600">{t('account.dataText')}</p>
      <Button
        variant="ghost"
        loading={download.isPending}
        onClick={() => {
          download.mutate();
        }}
      >
        {t('account.download')}
      </Button>
      {download.isError ? <FormAlert message={errorMessage(download.error)} /> : null}
    </div>
  );
}

/** Borrar la cuenta es para siempre: primero se explica y después se pide la contraseña. */
function EraseAccount() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [open, setOpen] = useState(false);
  const [password, setPassword] = useState('');
  const erase = useMutation({
    mutationFn: () => auth.eraseAccount(password),
    onSuccess: async () => {
      // Primero se sale de la página protegida, esperando a que cargue el inicio, y después se cierra la sesión: si no, mandaría
      // a iniciar sesión
      await navigate('/', { replace: true, flushSync: true, state: { accountErased: true } });
      auth.forget();
      // El aviso está arriba; la pantalla venía desplazada hasta el formulario
      document.documentElement.scrollTop = 0;
    },
  });

  const onSubmit = (event: FormEvent) => {
    event.preventDefault();
    if (password !== '') erase.mutate();
  };

  if (!open) {
    return (
      <Button
        variant="ghost"
        onClick={() => {
          setOpen(true);
        }}
      >
        {t('account.erase')}
      </Button>
    );
  }
  return (
    <form onSubmit={onSubmit} noValidate className="space-y-4">
      <p className="font-medium text-stone-900">{t('account.eraseWarning')}</p>
      <TextField
        label={t('account.currentPassword')}
        type="password"
        autoComplete="current-password"
        value={password}
        onChange={(event) => {
          setPassword(event.target.value);
        }}
      />
      {erase.isError ? <FormAlert message={errorMessage(erase.error)} /> : null}
      <div className="flex flex-wrap gap-3">
        <Button type="submit" loading={erase.isPending} disabled={password === ''}>
          {t('account.eraseConfirm')}
        </Button>
        <Button
          variant="ghost"
          onClick={() => {
            setOpen(false);
            setPassword('');
            erase.reset();
          }}
        >
          {t('account.eraseCancel')}
        </Button>
      </div>
    </form>
  );
}

export function PersonalData() {
  const { t } = useTranslation();
  return (
    <Card className="space-y-6">
      <h2 className="text-2xl text-stone-900">{t('account.dataTitle')}</h2>
      <DownloadData />
      <EraseAccount />
    </Card>
  );
}
