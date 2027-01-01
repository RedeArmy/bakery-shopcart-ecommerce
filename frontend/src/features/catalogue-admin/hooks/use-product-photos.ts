import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, unwrap } from '../../../shared/api';
import type { components } from '../../../shared/api/generated/schema';
import { useSession } from '../../../shared/auth';
import { videoPoster } from '../../../shared/lib/images/poster';
import { resizePhoto } from '../../../shared/lib/images/resize';
import { useIdempotencyKey } from '../../checkout/hooks/use-checkout';

/** El producto tal como lo ve la administración; las fotos y los videos salen de la misma petición. */
function useProductMedia<T>(
  idProduct: number,
  select: (product: components['schemas']['ProductDetail']) => T,
) {
  const { user } = useSession();
  return useQuery({
    select,
    queryKey: ['products', 'photos', user?.idUser ?? null, idProduct],
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/v1/admin/products/{id}', {
          params: { path: { id: idProduct } },
          signal,
        }),
      ),
  });
}

export const useProductPhotos = (idProduct: number) =>
  useProductMedia(idProduct, (product) => product.images ?? []);

export const useProductVideos = (idProduct: number) =>
  useProductMedia(idProduct, (product) => product.videos ?? []);

export function useUploadVideo(idProduct: number) {
  const withKey = useIdempotencyKey();
  const refresh = useRefresh();
  return useMutation({
    mutationFn: async ({ file, altText }: { file: File; altText: string }) => {
      const poster = await videoPoster(file);
      return withKey(async (key) =>
        unwrap(
          await api.POST('/api/v1/admin/products/{id}/videos', {
            params: { path: { id: idProduct }, header: { 'Idempotency-Key': key } },
            body: { video: '', poster: '' },
            bodySerializer: () => {
              const form = new FormData();
              form.append('altText', altText);
              form.append('video', file, 'video');
              form.append('poster', poster, 'poster');
              return form;
            },
          }),
        ),
      );
    },
    onSuccess: refresh,
  });
}

export function useRemoveVideo(idProduct: number) {
  const refresh = useRefresh();
  return useMutation({
    mutationFn: async (idVideo: number) => {
      unwrap<unknown>(
        await api.DELETE('/api/v1/admin/products/{id}/videos/{videoId}', {
          params: { path: { id: idProduct, videoId: idVideo } },
        }),
      );
    },
    onSuccess: refresh,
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
