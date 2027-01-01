/**
 * La portada de un video, tomada en el navegador: el servidor no procesa video. Es el cuadro del primer segundo (o de la mitad, si
 * dura menos), al ancho de una foto mediana.
 */
import { drawScaled, PHOTO_WIDTHS } from './resize';

const waitFor = (video: HTMLVideoElement, name: 'loadeddata' | 'seeked'): Promise<void> =>
  new Promise((resolve, reject) => {
    video.addEventListener(
      name,
      () => {
        resolve();
      },
      { once: true },
    );
    video.addEventListener(
      'error',
      () => {
        reject(new Error('The video could not be read'));
      },
      { once: true },
    );
  });

export async function videoPoster(file: File): Promise<Blob> {
  const url = URL.createObjectURL(file);
  const video = document.createElement('video');
  video.muted = true;
  video.preload = 'auto';
  try {
    const loaded = waitFor(video, 'loadeddata');
    video.src = url;
    await loaded;
    const sought = waitFor(video, 'seeked');
    video.currentTime = Math.min(1, (video.duration || 0) / 2);
    await sought;
    return await drawScaled(
      video,
      { width: video.videoWidth, height: video.videoHeight },
      PHOTO_WIDTHS.medium,
    );
  } finally {
    URL.revokeObjectURL(url);
  }
}
