import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../../shared/api';
import { Badge } from '../../../shared/ui/badge';
import { Button } from '../../../shared/ui/button';
import { TextField } from '../../../shared/ui/fields';
import {
  useMakePrimary,
  useProductPhotos,
  useRemovePhoto,
  useUploadPhoto,
} from '../hooks/use-product-photos';
import { ProductVideos } from './product-videos';

const MAX_PHOTOS = 5;

/** Las fotos de un producto: subir una, elegir la principal y quitarlas. */
export function ProductPhotos({ idProduct, name }: Readonly<{ idProduct: number; name: string }>) {
  const { t } = useTranslation();
  const photos = useProductPhotos(idProduct);
  const upload = useUploadPhoto(idProduct);
  const primary = useMakePrimary(idProduct);
  const remove = useRemovePhoto(idProduct);
  const input = useRef<HTMLInputElement>(null);
  const [file, setFile] = useState<File | null>(null);
  const [altText, setAltText] = useState('');
  const failure = photos.error ?? upload.error ?? primary.error ?? remove.error;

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
    <>
      <section className="space-y-4 border-t border-stone-200 pt-4">
        <p className="text-sm text-stone-600">
          {t('photos.count', { total: photos.data?.length ?? 0, max: MAX_PHOTOS })}
        </p>
        <ul className="flex flex-wrap gap-3">
          {photos.data?.map((photo) => (
            <li key={photo.idProductImage} className="w-40 space-y-2">
              <img
                src={photo.url}
                alt={photo.altText ?? name}
                className="aspect-[4/3] w-full rounded-control object-cover"
              />
              {photo.isPrimary === true ? (
                <Badge tone="success">{t('photos.primary')}</Badge>
              ) : (
                <Button
                  variant="ghost"
                  onClick={() => {
                    primary.mutate({
                      idImage: photo.idProductImage ?? 0,
                      altText: photo.altText ?? null,
                    });
                  }}
                >
                  {t('photos.makePrimary')}
                </Button>
              )}
              <Button
                variant="ghost"
                onClick={() => {
                  remove.mutate(photo.idProductImage ?? 0);
                }}
              >
                {t('photos.remove')}
              </Button>
            </li>
          ))}
        </ul>
        {photos.data?.length === 0 ? (
          <p className="text-sm text-stone-600">{t('photos.empty')}</p>
        ) : null}
        {(photos.data?.length ?? 0) < MAX_PHOTOS ? (
          <div className="space-y-3">
            <label className="block space-y-1 text-sm font-medium text-stone-800">
              {t('photos.file')}
              <input
                ref={input}
                type="file"
                accept="image/jpeg,image/png,image/webp"
                className="block w-full text-sm"
                onChange={(event) => {
                  setFile(event.target.files?.[0] ?? null);
                }}
              />
            </label>
            <TextField
              label={t('photos.altText')}
              hint={t('photos.altHint')}
              maxLength={200}
              value={altText}
              onChange={(event) => {
                setAltText(event.target.value);
              }}
            />
            <Button disabled={file === null} loading={upload.isPending} onClick={send}>
              {t('photos.upload')}
            </Button>
          </div>
        ) : null}
        {failure === null ? null : (
          <p role="alert" className="text-sm text-red-900">
            {errorMessage(failure)}
          </p>
        )}
      </section>
      <ProductVideos idProduct={idProduct} />
    </>
  );
}
