import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../../shared/api';
import { Badge } from '../../../shared/ui/badge';
import { Button } from '../../../shared/ui/button';
import { RemoveConfirmation, useCardMode } from '../../../shared/ui/remove-confirmation';
import { useSaveBankAccount, valuesOf } from '../hooks/use-bank-account-admin';
import type { BankAccount } from '../hooks/use-bank-account-admin';
import { BankAccountForm } from './bank-account-form';

/** Una cuenta en la administración: sus datos y las acciones (editar, quitar o reactivar). */
export function BankAccountCard({ account }: Readonly<{ account: BankAccount }>) {
  const { t } = useTranslation();
  const save = useSaveBankAccount(account.idBankAccount);
  const { mode, edit, remove, close } = useCardMode();
  const active = account.isActive !== false;
  const change = (isActive: boolean) => ({ values: valuesOf(account), isActive });

  if (mode === 'edit') {
    return (
      <li>
        <BankAccountForm account={account} onDone={close} />
      </li>
    );
  }

  return (
    <li className="space-y-3 rounded-card border border-stone-200 bg-white p-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h3 className="font-display text-lg text-stone-900">{account.bankName}</h3>
        <Badge tone={active ? 'success' : 'neutral'}>
          {active ? t('bankAccounts.status.active') : t('bankAccounts.status.inactive')}
        </Badge>
      </div>
      <p className="text-sm text-stone-700">
        {t(`bankAccounts.types.${account.accountType}`)} · {account.accountNumber}
      </p>
      <p className="text-sm text-stone-600">{account.holderName}</p>
      {account.instructions ? (
        <p className="text-sm text-stone-600">{account.instructions}</p>
      ) : null}

      {mode === 'view' ? (
        <div className="flex flex-wrap gap-3">
          <Button variant="secondary" onClick={edit}>
            {t('bankAccounts.edit')}
          </Button>
          {active ? (
            <Button variant="ghost" onClick={remove}>
              {t('bankAccounts.remove')}
            </Button>
          ) : (
            <Button
              variant="ghost"
              loading={save.isPending}
              onClick={() => {
                save.mutate(change(true));
              }}
            >
              {t('bankAccounts.reactivate')}
            </Button>
          )}
        </div>
      ) : null}
      {mode === 'view' && save.isError ? (
        <p role="alert" className="text-sm text-red-900">
          {errorMessage(save.error)}
        </p>
      ) : null}

      {mode === 'remove' ? (
        <RemoveConfirmation
          prefix="bankAccounts"
          deactivation={{
            isPending: save.isPending,
            error: save.error,
            mutate: (_, options) => {
              save.mutate(change(false), options);
            },
          }}
          onClose={close}
        />
      ) : null}
    </li>
  );
}
