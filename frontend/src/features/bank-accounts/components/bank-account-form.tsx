import { zodResolver } from '@hookform/resolvers/zod';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { ApiError, errorMessage } from '../../../shared/api';
import { Button } from '../../../shared/ui/button';
import { SelectField, TextField } from '../../../shared/ui/fields';
import { fieldError } from '../../auth/components/auth-layout';
import {
  useCreateBankAccount,
  useSaveBankAccount,
  valuesOf,
} from '../hooks/use-bank-account-admin';
import type { BankAccount } from '../hooks/use-bank-account-admin';
import { GUATEMALAN_BANKS, isGuatemalanBank } from '../model/banks';
import { ACCOUNT_TYPES, bankAccountSchema, EMPTY_BANK_ACCOUNT } from '../model/schemas';
import type { BankAccountValues } from '../model/schemas';

// Una cuenta guardada con un nombre que no está en la lista obliga a elegir el banco antes de guardarla
const defaultsOf = (account: BankAccount): BankAccountValues => {
  const values = valuesOf(account);
  return isGuatemalanBank(values.bankName) ? values : { ...values, bankName: '' };
};

/** Alta o edición de una cuenta. Editar conserva si está activa o no. */
export function BankAccountForm({
  account,
  onDone,
}: Readonly<{ account?: BankAccount; onDone: () => void }>) {
  const { t } = useTranslation();
  const create = useCreateBankAccount();
  const save = useSaveBankAccount(account?.idBankAccount ?? 0);
  const {
    register,
    handleSubmit,
    formState: { errors },
  } = useForm<BankAccountValues>({
    resolver: zodResolver(bankAccountSchema),
    defaultValues: account === undefined ? EMPTY_BANK_ACCOUNT : defaultsOf(account),
  });

  const submitting = account === undefined ? create : save;
  const submit = (values: BankAccountValues) => {
    if (account === undefined) create.mutate(values, { onSuccess: onDone });
    else save.mutate({ values, isActive: account.isActive !== false }, { onSuccess: onDone });
  };

  return (
    <form
      onSubmit={(event) => void handleSubmit(submit)(event)}
      noValidate
      className="space-y-4 rounded-card border border-stone-200 bg-white p-4"
    >
      <h3 className="font-display text-lg text-stone-900">
        {account === undefined ? t('bankAccounts.newTitle') : t('bankAccounts.editTitle')}
      </h3>
      <div className="grid gap-4 sm:grid-cols-2">
        <SelectField
          label={t('bankAccounts.fields.bankName')}
          error={fieldError(t, errors.bankName?.message)}
          {...register('bankName')}
        >
          <option value="">{t('bankAccounts.chooseBank')}</option>
          {GUATEMALAN_BANKS.map((bank) => (
            <option key={bank} value={bank}>
              {bank}
            </option>
          ))}
        </SelectField>
        <SelectField label={t('bankAccounts.fields.accountType')} {...register('accountType')}>
          {ACCOUNT_TYPES.map((type) => (
            <option key={type} value={type}>
              {t(`bankAccounts.types.${type}`)}
            </option>
          ))}
        </SelectField>
        <TextField
          label={t('bankAccounts.fields.accountNumber')}
          error={fieldError(t, errors.accountNumber?.message)}
          {...register('accountNumber')}
        />
        <TextField
          label={t('bankAccounts.fields.holderName')}
          error={fieldError(t, errors.holderName?.message)}
          {...register('holderName')}
        />
      </div>
      <TextField
        label={t('bankAccounts.fields.instructions')}
        hint={t('bankAccounts.instructionsHint')}
        optionalLabel={t('common.optional')}
        error={fieldError(t, errors.instructions?.message)}
        {...register('instructions')}
      />
      {submitting.isError ? (
        <p role="alert" className="rounded-control bg-red-50 px-4 py-3 text-sm text-red-900">
          {submitting.error instanceof ApiError && submitting.error.code === 'CONFLICT'
            ? t('bankAccounts.duplicate')
            : errorMessage(submitting.error)}
        </p>
      ) : null}
      <div className="flex gap-3">
        <Button type="submit" loading={submitting.isPending}>
          {account === undefined ? t('bankAccounts.create') : t('bankAccounts.save')}
        </Button>
        <Button variant="ghost" onClick={onDone}>
          {t('common.close')}
        </Button>
      </div>
    </form>
  );
}
