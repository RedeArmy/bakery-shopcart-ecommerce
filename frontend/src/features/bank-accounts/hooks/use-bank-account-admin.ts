import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, unwrap } from '../../../shared/api';
import type { components } from '../../../shared/api/generated/schema';
import { useSession } from '../../../shared/auth';
import { useIdempotencyKey } from '../../checkout/hooks/use-checkout';
import type { BankAccountValues } from '../model/schemas';

export type BankAccount = components['schemas']['BankAccount'];

/** Todas las cuentas, también las desactivadas. */
export function useAdminBankAccounts() {
  const { user } = useSession();
  return useQuery({
    queryKey: ['bank-accounts', 'admin', user?.idUser ?? null],
    enabled: user?.role === 'Administrator',
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/v1/admin/bank-accounts', { signal })),
  });
}

export const valuesOf = (account: BankAccount): BankAccountValues => ({
  bankName: account.bankName,
  accountType: account.accountType,
  accountNumber: account.accountNumber,
  holderName: account.holderName,
  instructions: account.instructions ?? '',
});

// Un texto vacío viaja como nulo: el servidor lo guarda sin instrucciones
const bodyOf = (values: BankAccountValues, isActive: boolean) => ({
  ...values,
  instructions: values.instructions === '' ? null : values.instructions,
  isActive,
});

// Las cuentas también viajan en la vista de métodos de pago del checkout
const useRefresh = () => {
  const queryClient = useQueryClient();
  return async () => {
    await queryClient.invalidateQueries({ queryKey: ['bank-accounts'] });
    await queryClient.invalidateQueries({ queryKey: ['payment-methods'] });
  };
};

/** Agrega una cuenta. Con la misma llave, repetir el envío no la crea dos veces. */
export function useCreateBankAccount() {
  const refresh = useRefresh();
  const withKey = useIdempotencyKey();
  return useMutation({
    mutationFn: async (values: BankAccountValues) => {
      const created = await withKey(async (key) =>
        unwrap(
          await api.POST('/api/v1/admin/bank-accounts', {
            params: { header: { 'Idempotency-Key': key } },
            body: bodyOf(values, true),
          }),
        ),
      );
      return created.idBankAccount;
    },
    onSuccess: refresh,
  });
}

/** Edita, desactiva o reactiva: el API pide siempre todos los datos. */
export function useSaveBankAccount(idBankAccount: number) {
  const refresh = useRefresh();
  return useMutation({
    mutationFn: async ({ values, isActive }: { values: BankAccountValues; isActive: boolean }) =>
      unwrap(
        await api.PUT('/api/v1/admin/bank-accounts/{id}', {
          params: { path: { id: idBankAccount } },
          body: bodyOf(values, isActive),
        }),
      ),
    onSuccess: refresh,
  });
}
