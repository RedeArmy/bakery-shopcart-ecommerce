import { z } from 'zod';

// Los límites repiten los del API (docs/api/openapi): el servidor sigue decidiendo.
const whole = (min: number, max: number) =>
  z
    .string()
    .trim()
    .regex(/^\d{1,3}$/, { error: 'shopSettings.validation.range' })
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
  maxCashOrderUnits: [1, 999],
  maxCashDaysAhead: [7, 730],
  maxOrdersPerDay: [0, 999],
} as const;

export const settingsSchema = z.object({
  reservationMinutes: whole(...RANGES.reservationMinutes),
  depositReservationHours: whole(...RANGES.depositReservationHours),
  minDepositHours: whole(...RANGES.minDepositHours),
  rejectionGraceHours: whole(...RANGES.rejectionGraceHours),
  maxDepositAttempts: whole(...RANGES.maxDepositAttempts),
  maxDeliveryDaysAhead: whole(...RANGES.maxDeliveryDaysAhead),
  maxOpenCashOrders: whole(...RANGES.maxOpenCashOrders),
  maxCashOrderUnits: whole(...RANGES.maxCashOrderUnits),
  maxCashDaysAhead: whole(...RANGES.maxCashDaysAhead),
  maxOrdersPerDay: whole(...RANGES.maxOrdersPerDay),
  // Las casillas marcadas llegan como texto; al menos un día queda abierto
  closedWeekdays: z.array(z.string()).max(6, { error: 'shopSettings.validation.weekdays' }),
});

export type SettingsValues = z.infer<typeof settingsSchema>;
