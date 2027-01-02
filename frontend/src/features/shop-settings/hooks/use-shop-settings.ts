import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, unwrap } from '../../../shared/api';
import type { components } from '../../../shared/api/generated/schema';
import { useSession } from '../../../shared/auth';
import type { SettingsValues } from '../model/schema';

export type ShopSettings = components['schemas']['ShopSettings'];

export function useShopSettings() {
  const { user } = useSession();
  return useQuery({
    queryKey: ['shop-settings', user?.idUser ?? null],
    enabled: user?.role === 'Administrator',
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/v1/admin/shop-settings', { signal })),
  });
}

const toBody = (values: SettingsValues): ShopSettings => ({
  reservationMinutes: Number(values.reservationMinutes),
  depositReservationHours: Number(values.depositReservationHours),
  minDepositHours: Number(values.minDepositHours),
  rejectionGraceHours: Number(values.rejectionGraceHours),
  maxDepositAttempts: Number(values.maxDepositAttempts),
  maxDeliveryDaysAhead: Number(values.maxDeliveryDaysAhead),
  maxOpenCashOrders: Number(values.maxOpenCashOrders),
  maxCashOrderUnits: Number(values.maxCashOrderUnits),
  maxCashDaysAhead: Number(values.maxCashDaysAhead),
  maxOrdersPerDay: Number(values.maxOrdersPerDay),
  closedWeekdays: values.closedWeekdays.map(Number),
});

export function useUpdateShopSettings() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (values: SettingsValues) =>
      unwrap(await api.PUT('/api/v1/admin/shop-settings', { body: toBody(values) })),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['shop-settings'] });
    },
  });
}
