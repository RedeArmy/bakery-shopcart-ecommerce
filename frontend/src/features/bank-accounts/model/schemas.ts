import { z } from 'zod';
import { isGuatemalanBank } from './banks';

// Los mensajes son claves de i18n; los límites repiten los del API (docs/api/openapi): el servidor sigue decidiendo.
export const ACCOUNT_TYPES = ['Checking', 'Savings'] as const;

const required = (max: number) =>
  z
    .string()
    .trim()
    .min(1, { error: 'bankAccounts.validation.required' })
    .max(max, { error: 'bankAccounts.validation.tooLong' });

/** Una cuenta donde los clientes depositan. */
export const bankAccountSchema = z.object({
  bankName: z.string().refine(isGuatemalanBank, { error: 'bankAccounts.validation.chooseBank' }),
  accountType: z.enum(ACCOUNT_TYPES),
  accountNumber: required(30),
  holderName: required(120),
  instructions: z.string().trim().max(300, { error: 'bankAccounts.validation.tooLong' }),
});

export type BankAccountValues = z.infer<typeof bankAccountSchema>;

export const EMPTY_BANK_ACCOUNT: BankAccountValues = {
  bankName: '',
  accountType: 'Checking',
  accountNumber: '',
  holderName: '',
  instructions: '',
};
