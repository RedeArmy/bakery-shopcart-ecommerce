/** Las fotos y los videos de un producto como una sola tira, y las cuentas de la lupa. */
import type { components } from '../../../shared/api/generated/schema';

type Product = components['schemas']['ProductDetail'];

export type Media =
  | { kind: 'photo'; key: string; url: string; alt: string }
  | { kind: 'video'; key: string; url: string; poster: string; alt: string };

/** Primero las fotos, en el orden del servidor (la principal va delante), y al final los videos. */
export const mediaOf = (product: Pick<Product, 'images' | 'videos' | 'name'>): Media[] => [
  ...(product.images ?? []).map((image) => ({
    kind: 'photo' as const,
    key: `photo-${String(image.idProductImage)}`,
    url: image.url ?? '',
    alt: image.altText ?? product.name,
  })),
  ...(product.videos ?? []).map((video) => ({
    kind: 'video' as const,
    key: `video-${String(video.idProductVideo)}`,
    url: video.url,
    poster: video.posterUrl,
    alt: video.altText ?? product.name,
  })),
];

export const ZOOM = 2.5;
const LENS = 1 / ZOOM;

const clamp = (value: number, max: number): number => Math.min(max, Math.max(0, value));

/** Dónde queda la lupa (en fracciones del lado) para un puntero en (x, y): centrada en él sin salirse de la foto. */
export const lensAt = (x: number, y: number): { left: number; top: number } => ({
  left: clamp(x - LENS / 2, 1 - LENS),
  top: clamp(y - LENS / 2, 1 - LENS),
});

/** El siguiente o el anterior, dando la vuelta en los extremos. */
export const step = (index: number, delta: number, total: number): number =>
  (index + delta + total) % total;
