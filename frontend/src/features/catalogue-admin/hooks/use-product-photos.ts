import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, unwrap } from '../../../shared/api';
import { useSession } from '../../../shared/auth';
import { resizePhoto } from '../../../shared/lib/images/resize';
import { useIdempotencyKey } from '../../checkout/hooks/use-checkout';

export function useProductPhotos(idProduct: number) {
  const { user } = useSession();
  return useQuery({
    queryKey: ['products', 'photos', user?.idUser ?? null, idProduct],
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/v1/admin/products/{id}', {
          params: { path: { id: idProduct } },
          signal,
        }),
      ).images ?? [],
  });
}

/** Las fotos se ven en la administración, en el catálogo y en la ficha: todo lo de productos se vuelve a pedir. */
function useRefresh() {
  const queryClient = useQueryClient();
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ['products'] }),
      queryClient.invalidateQueries({ queryKey: ['product'] }),
    ]);
}

export function useUploadPhoto(idProduct: number) {
  const withKey = useIdempotencyKey();
  const refresh = useRefresh();
  return useMutation({
    mutationFn: async ({ file, altText }: { file: File; altText: string }) => {
      const sizes = await resizePhoto(file);
      return withKey(async (key) =>
        unwrap(
          await api.POST('/api/v1/admin/products/{id}/images', {
            params: { path: { id: idProduct }, header: { 'Idempotency-Key': key } },
            // El contrato describe los archivos como binarios; el cuerpo real se arma como multipart
            body: { small: '', medium: '', large: '' },
            bodySerializer: () => {
              const form = new FormData();
              form.append('altText', altText);
              for (const [size, blob] of Object.entries(sizes)) form.append(size, blob, size);
              return form;
            },
          }),
        ),
      );
    },
    onSuccess: refresh,
  });
}

export function useMakePrimary(idProduct: number) {
  const withKey = useIdempotencyKey();
  const refresh = useRefresh();
  return useMutation({
    mutationFn: (image: { idImage: number; altText: string | null }) =>
      withKey(async (key) =>
        unwrap(
          await api.PATCH('/api/v1/admin/products/{id}/images/{imageId}', {
            params: {
              path: { id: idProduct, imageId: image.idImage },
              header: { 'Idempotency-Key': key },
            },
            body: { isPrimary: true, altText: image.altText },
          }),
        ),
      ),
    onSuccess: refresh,
  });
}

export function useRemovePhoto(idProduct: number) {
  const refresh = useRefresh();
  return useMutation({
    mutationFn: async (idImage: number) => {
      unwrap<unknown>(
        await api.DELETE('/api/v1/admin/products/{id}/images/{imageId}', {
          params: { path: { id: idProduct, imageId: idImage } },
        }),
      );
    },
    onSuccess: refresh,
  });
}
