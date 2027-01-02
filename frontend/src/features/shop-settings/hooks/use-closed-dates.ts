import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, unwrap } from '../../../shared/api';
import type { components } from '../../../shared/api/generated/schema';
import { useSession } from '../../../shared/auth';

export type ClosedDates = components['schemas']['ClosedDates'];

export function useClosedDates() {
  const { user } = useSession();
  return useQuery({
    queryKey: ['closed-dates', user?.idUser ?? null],
    enabled: user?.role === 'Administrator',
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/v1/admin/closed-dates', { signal })),
  });
}

function useRefresh() {
  const queryClient = useQueryClient();
  return async () => {
    await queryClient.invalidateQueries({ queryKey: ['closed-dates'] });
  };
}

export function useCloseDate() {
  const refresh = useRefresh();
  return useMutation({
    mutationFn: async ({ date, reason }: { date: string; reason: string }) =>
      unwrap(
        await api.PUT('/api/v1/admin/closed-dates/{date}', {
          params: { path: { date } },
          body: { reason: reason.trim() === '' ? null : reason.trim() },
        }),
      ),
    onSuccess: refresh,
  });
}

export function useReopenDate() {
  const refresh = useRefresh();
  return useMutation({
    mutationFn: async (date: string) =>
      unwrap(await api.DELETE('/api/v1/admin/closed-dates/{date}', { params: { path: { date } } })),
    onSuccess: refresh,
  });
}
