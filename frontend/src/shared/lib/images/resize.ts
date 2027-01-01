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

/** Dibuja una imagen o el cuadro de un video a un ancho máximo, en WebP o en JPEG. */
export async function drawScaled(
  source: CanvasImageSource,
  size: Readonly<{ width: number; height: number }>,
  width: number,
): Promise<Blob> {
  const scale = Math.min(1, width / size.width);
  const canvas = document.createElement('canvas');
  canvas.width = Math.round(size.width * scale);
  canvas.height = Math.round(size.height * scale);
  const context = canvas.getContext('2d');
  if (context === null) throw new Error('Canvas is not available');
  context.drawImage(source, 0, 0, canvas.width, canvas.height);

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
      small: await drawScaled(image, image, PHOTO_WIDTHS.small),
      medium: await drawScaled(image, image, PHOTO_WIDTHS.medium),
      large: await drawScaled(image, image, PHOTO_WIDTHS.large),
    };
  } finally {
    image.close();
  }
}
