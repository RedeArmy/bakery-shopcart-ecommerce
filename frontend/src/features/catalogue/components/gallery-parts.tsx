import { useTranslation } from 'react-i18next';
import { ChevronLeftIcon, ChevronRightIcon, PlayIcon } from '../../../shared/ui/icons';
import { photoSize } from '../../../shared/ui/product-image';
import type { Media } from '../model/gallery';

/** Las miniaturas: al pasar el ratón, enfocar o tocar una, pasa a ser la que se ve. */
export function Thumbnails({
  media,
  current,
  onSelect,
  className,
}: Readonly<{
  media: readonly Media[];
  current: number;
  onSelect: (index: number) => void;
  className: string;
}>) {
  const { t } = useTranslation();
  return (
    <ul className={className}>
      {media.map((item, index) => (
        <li key={item.key} className="shrink-0">
          <button
            type="button"
            aria-label={t(item.kind === 'video' ? 'gallery.showVideo' : 'gallery.showPhoto', {
              number: index + 1,
              total: media.length,
            })}
            aria-current={index === current}
            onMouseEnter={() => {
              onSelect(index);
            }}
            onFocus={() => {
              onSelect(index);
            }}
            onClick={() => {
              onSelect(index);
            }}
            className="relative block size-14 overflow-hidden rounded-control border-2 border-stone-300 bg-white aria-[current=true]:border-accent"
          >
            <img
              src={item.kind === 'video' ? item.poster : photoSize(item.url, 'small')}
              alt=""
              className="size-full object-contain"
            />
            {item.kind === 'video' ? (
              <span className="absolute inset-0 grid place-items-center bg-stone-900/30 text-white">
                <PlayIcon />
              </span>
            ) : null}
          </button>
        </li>
      ))}
    </ul>
  );
}

const ARROW =
  'absolute top-1/2 z-10 grid size-11 -translate-y-1/2 place-items-center rounded-full border-2 border-stone-900 bg-white/90 text-stone-900 hover:bg-butter';

export function Arrows({ onMove }: Readonly<{ onMove: (delta: number) => void }>) {
  const { t } = useTranslation();
  return (
    <>
      <button
        type="button"
        aria-label={t('gallery.previous')}
        onClick={() => {
          onMove(-1);
        }}
        className={`${ARROW} left-2`}
      >
        <ChevronLeftIcon />
      </button>
      <button
        type="button"
        aria-label={t('gallery.next')}
        onClick={() => {
          onMove(1);
        }}
        className={`${ARROW} right-2`}
      >
        <ChevronRightIcon />
      </button>
    </>
  );
}

/** El video que se está viendo. Empieza solo y sin sonido; los controles son los del navegador. */
export function Video({ item }: Readonly<{ item: Extract<Media, { kind: 'video' }> }>) {
  return (
    // Los videos de producto se suben sin subtítulos; su descripción es el nombre accesible
    <video
      src={item.url}
      poster={item.poster}
      aria-label={item.alt}
      controls
      autoPlay
      muted
      playsInline
      preload="metadata"
      className="size-full bg-stone-900 object-contain"
    />
  );
}
