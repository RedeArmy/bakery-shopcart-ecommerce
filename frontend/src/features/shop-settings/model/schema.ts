import { z } from 'zod';

// Los límites repiten los del API (docs/api/openapi): el servidor sigue decidiendo.
const amount = z
  .string()
  .trim()
  .regex(/^[0-9]{1,5}\.[0-9]{2}$/, { error: 'shopSettings.validation.amount' })
  .refine((value) => Number(value) <= 10_000, { error: 'shopSettings.validation.amount' });

const whole = (min: number, max: number) =>
  z
    .string()
    .trim()
    .regex(/^[0-9]{1,3}$/, { error: 'shopSettings.validation.range' })
    .refine((value) => Number(value) >= min && Number(value) <= max, {
      error: 'shopSettings.validation.range',
    });

export const RANGES = {
  reservationMinutes: [5, 120],
  depositReservationHours: [1, 168],
  minDepositHours: [1, 72],
  rejectionGraceHours: [1, 168],
  maxDepositAttempts: [1, 10],
  maxDeliveryDaysAhead: [1, 730],
  maxOpenCashOrders: [1, 100],
} as const;

export const settingsSchema = z.object({
  shippingCost: amount,
  freeShippingFrom: amount,
  reservationMinutes: whole(...RANGES.reservationMinutes),
  depositReservationHours: whole(...RANGES.depositReservationHours),
  minDepositHours: whole(...RANGES.minDepositHours),
  rejectionGraceHours: whole(...RANGES.rejectionGraceHours),
  maxDepositAttempts: whole(...RANGES.maxDepositAttempts),
  maxDeliveryDaysAhead: whole(...RANGES.maxDeliveryDaysAhead),
  maxOpenCashOrders: whole(...RANGES.maxOpenCashOrders),
});

export type SettingsValues = z.infer<typeof settingsSchema>;
