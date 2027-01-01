import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../../shared/api';
import { Button } from '../../../shared/ui/button';
import { TextField } from '../../../shared/ui/fields';
import { useProductVideos, useRemoveVideo, useUploadVideo } from '../hooks/use-product-photos';

export const MAX_VIDEOS = 2;
const MAX_BYTES = 20 * 1024 * 1024;

/** Los videos de un producto: subir hasta dos y quitarlos. La portada la toma el navegador al subir. */
export function ProductVideos({ idProduct }: Readonly<{ idProduct: number }>) {
  const { t } = useTranslation();
  const videos = useProductVideos(idProduct);
  const upload = useUploadVideo(idProduct);
  const remove = useRemoveVideo(idProduct);
  const input = useRef<HTMLInputElement>(null);
  const [file, setFile] = useState<File | null>(null);
  const [altText, setAltText] = useState('');
  const failure = videos.error ?? upload.error ?? remove.error;
  const total = videos.data?.length ?? 0;
  const tooLarge = file !== null && file.size > MAX_BYTES;

  const send = (): void => {
    if (file === null) return;
    upload.mutate(
      { file, altText: altText.trim() },
      {
        onSuccess: () => {
          setFile(null);
          setAltText('');
          if (input.current !== null) input.current.value = '';
        },
      },
    );
  };

  return (
    <section className="space-y-4 border-t border-stone-200 pt-4">
      <p className="text-sm text-stone-600">{t('photos.videoCount', { total, max: MAX_VIDEOS })}</p>
      <ul className="flex flex-wrap gap-3">
        {videos.data?.map((video) => (
          <li key={video.idProductVideo} className="w-40 space-y-2">
            <img
              src={video.posterUrl}
              alt={video.altText ?? ''}
              className="aspect-[4/3] w-full rounded-control object-cover"
            />
            <Button
              variant="ghost"
              onClick={() => {
                remove.mutate(video.idProductVideo);
              }}
            >
              {t('photos.removeVideo')}
            </Button>
          </li>
        ))}
      </ul>
      {videos.data?.length === 0 ? (
        <p className="text-sm text-stone-600">{t('photos.noVideos')}</p>
      ) : null}
      {total < MAX_VIDEOS ? (
        <div className="space-y-3">
          <label className="block space-y-1 text-sm font-medium text-stone-800">
            {t('photos.videoFile')}
            <input
              ref={input}
              type="file"
              accept="video/mp4,video/webm"
              className="block w-full text-sm"
              onChange={(event) => {
                setFile(event.target.files?.[0] ?? null);
              }}
            />
          </label>
          <p className="text-sm text-stone-600">{t('photos.videoHint')}</p>
          <TextField
            label={t('photos.videoDescription')}
            maxLength={200}
            value={altText}
            onChange={(event) => {
              setAltText(event.target.value);
            }}
          />
          {tooLarge ? (
            <p role="alert" className="text-sm text-red-900">
              {t('photos.videoTooLarge')}
            </p>
          ) : null}
          <Button disabled={file === null || tooLarge} loading={upload.isPending} onClick={send}>
            {t('photos.uploadVideo')}
          </Button>
        </div>
      ) : null}
      {failure === null ? null : (
        <p role="alert" className="text-sm text-red-900">
          {errorMessage(failure)}
        </p>
      )}
    </section>
  );
}
