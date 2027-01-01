/**
 * Reduce una foto en el navegador a los tres tamaños que guarda la tienda (TD-43): el servidor no procesa imágenes. Volver a
 * dibujarla también descarta sus metadatos, como el lugar donde se tomó.
 */
export const PHOTO_WIDTHS = { small: 320, medium: 800, large: 1600 } as const;

export type PhotoSize = keyof typeof PHOTO_WIDTHS;

const QUALITY = 0.82;

const toBlob = (canvas: HTMLCanvasElement, type: string): Promise<Blob | null> =>
  new Promise((resolve) => {
    canvas.toBlob(resolve, type, QUALITY);
  });

async function draw(image: ImageBitmap, width: number): Promise<Blob> {
  const scale = Math.min(1, width / image.width);
  const canvas = document.createElement('canvas');
  canvas.width = Math.round(image.width * scale);
  canvas.height = Math.round(image.height * scale);
  const context = canvas.getContext('2d');
  if (context === null) throw new Error('Canvas is not available');
  context.drawImage(image, 0, 0, canvas.width, canvas.height);

  // Un navegador que no sabe escribir WebP devuelve PNG: ahí se usa JPEG
  const webp = await toBlob(canvas, 'image/webp');
  const blob = webp?.type === 'image/webp' ? webp : await toBlob(canvas, 'image/jpeg');
  if (blob === null) throw new Error('The image could not be converted');
  return blob;
}

export async function resizePhoto(file: File): Promise<Record<PhotoSize, Blob>> {
  const image = await createImageBitmap(file);
  try {
    return {
      small: await draw(image, PHOTO_WIDTHS.small),
      medium: await draw(image, PHOTO_WIDTHS.medium),
      large: await draw(image, PHOTO_WIDTHS.large),
    };
  } finally {
    image.close();
  }
}
