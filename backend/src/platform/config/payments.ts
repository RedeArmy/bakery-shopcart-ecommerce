import { z } from 'zod';

export const paymentsEnvSchema = z.object({
  PAYMENT_PROOFS_DIR: z.string().default('/data/payment-proofs'),
});

export type PaymentsEnv = z.infer<typeof paymentsEnvSchema>;
