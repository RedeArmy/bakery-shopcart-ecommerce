import { useMutation } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useLocation } from 'react-router-dom';
import { errorMessage } from '../../../shared/api';
import { auth } from '../../../shared/auth';
import { Button } from '../../../shared/ui/button';
import { AuthLayout, FormAlert } from '../components/auth-layout';
import { linkToken } from '../model/link-token';

/** Confirma el correo con un botón: abrir el enlace no basta, porque los antivirus del correo también abren enlaces. */
export function VerifyEmailPage() {
  const { t } = useTranslation();
  const token = linkToken(useLocation().hash);
  const verify = useMutation({ mutationFn: () => auth.verifyEmail(token) });

  let content = (
    <Button
      className="w-full"
      loading={verify.isPending}
      onClick={() => {
        verify.mutate();
      }}
    >
      {t('account.verifySubmit')}
    </Button>
  );
  if (token === '') content = <FormAlert message={t('errors.codes.INVALID_TOKEN')} />;
  if (verify.isSuccess) content = <output className="block">{t('account.verifyDone')}</output>;

  return (
    <AuthLayout
      title={t('account.verifyTitle')}
      subtitle={t('account.verifySubtitle')}
      question={t('account.linkProblem')}
      switchLabel={t('account.title')}
      switchTo="/account"
      switchState={null}
    >
      {content}
      {verify.isError ? <FormAlert message={errorMessage(verify.error)} /> : null}
    </AuthLayout>
  );
}
