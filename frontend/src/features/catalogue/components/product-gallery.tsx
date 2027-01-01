import { useEffect, useRef, useState } from 'react';
import type { PointerEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { photoSize } from '../../../shared/ui/product-image';
import { lensAt, step, ZOOM } from '../model/gallery';
import type { Media } from '../model/gallery';
import { Arrows, Thumbnails, Video } from './gallery-parts';
import { GalleryViewer } from './gallery-viewer';

const percent = (fraction: number): string => `${String(fraction * 100)}%`;

/** La vista ampliada junto a la foto: la misma imagen, a su tamaño grande, desplazada según dónde esté la lupa. */
function ZoomPane({ url, lens }: Readonly<{ url: string; lens: { left: number; top: number } }>) {
  return (
    <div
      data-testid="zoom-pane"
      aria-hidden="true"
      className="pointer-events-none absolute left-[calc(100%+1.5rem)] top-0 z-30 hidden aspect-square w-full overflow-hidden rounded-card border-2 border-stone-900 bg-white shadow-xl md:block"
    >
      <img
        src={photoSize(url, 'large')}
        alt=""
        className="absolute max-w-none object-contain"
        style={{
          width: percent(ZOOM),
          height: percent(ZOOM),
          left: percent(-lens.left * ZOOM),
          top: percent(-lens.top * ZOOM),
        }}
      />
    </div>
  );
}

/**
 * La galería de la ficha: miniaturas al lado, una foto o video grande que se pasa con las flechas o deslizando, lupa al pasar el
 * ratón y visor a pantalla completa al hacer clic.
 */
export function ProductGallery({ media }: Readonly<{ media: readonly Media[] }>) {
  const { t } = useTranslation();
  const [index, setIndex] = useState(0);
  const [lens, setLens] = useState<{ left: number; top: number } | null>(null);
  const [viewing, setViewing] = useState(false);
  const track = useRef<HTMLUListElement>(null);
  const current = Math.min(index, media.length - 1);
  const item = media[current];

  // Al elegir con una miniatura o una flecha, la tira se coloca en ese sitio sin animación
  useEffect(() => {
    const list = track.current;
    if (list === null || list.clientWidth === 0) return;
    if (Math.round(list.scrollLeft / list.clientWidth) !== current) {
      list.scrollLeft = current * list.clientWidth;
    }
  }, [current]);

  const select = (next: number): void => {
    setIndex(next);
    setLens(null);
  };

  const move = (delta: number): void => {
    select(step(current, delta, media.length));
  };

  const follow = (event: PointerEvent<HTMLElement>): void => {
    // La lupa es solo para el ratón: con el dedo se desliza y se toca
    if (event.pointerType !== 'mouse') return;
    const box = event.currentTarget.getBoundingClientRect();
    if (box.width === 0) return;
    setLens(lensAt((event.clientX - box.left) / box.width, (event.clientY - box.top) / box.height));
  };

  return (
    <div className="flex gap-3">
      {media.length > 1 ? (
        <Thumbnails
          media={media}
          current={current}
          onSelect={select}
          className="hidden flex-col gap-2 md:flex"
        />
      ) : null}
      <div className="min-w-0 flex-1 space-y-3">
        <div className="relative">
          <ul
            ref={track}
            onScroll={(event) => {
              const list = event.currentTarget;
              if (list.clientWidth === 0) return;
              const next = Math.round(list.scrollLeft / list.clientWidth);
              if (next !== current) select(next);
            }}
            className="flex aspect-square snap-x snap-mandatory overflow-x-auto rounded-card border-2 border-stone-900 bg-white [scrollbar-width:none]"
          >
            {media.map((slide, position) => (
              <li
                key={slide.key}
                aria-hidden={position !== current}
                className="size-full shrink-0 snap-start"
              >
                {slide.kind === 'video' && position === current ? (
                  <Video item={slide} />
                ) : (
                  <button
                    type="button"
                    tabIndex={position === current ? 0 : -1}
                    aria-label={t('gallery.open', { name: slide.alt })}
                    onClick={() => {
                      setViewing(true);
                    }}
                    onPointerMove={slide.kind === 'photo' ? follow : undefined}
                    onPointerLeave={() => {
                      setLens(null);
                    }}
                    className="relative block size-full cursor-zoom-in"
                  >
                    <img
                      src={slide.kind === 'video' ? slide.poster : photoSize(slide.url, 'medium')}
                      srcSet={
                        slide.kind === 'photo' && slide.url !== photoSize(slide.url, 'large')
                          ? `${photoSize(slide.url, 'medium')} 800w, ${photoSize(slide.url, 'large')} 1600w`
                          : undefined
                      }
                      sizes="(min-width: 768px) 45vw, 100vw"
                      alt={slide.alt}
                      loading={position === 0 ? 'eager' : 'lazy'}
                      className="size-full object-contain"
                    />
                    {lens !== null && position === current ? (
                      <span
                        data-testid="lens"
                        aria-hidden="true"
                        className="pointer-events-none absolute hidden border border-stone-900 bg-sky/40 md:block"
                        style={{
                          left: percent(lens.left),
                          top: percent(lens.top),
                          width: percent(1 / ZOOM),
                          height: percent(1 / ZOOM),
                        }}
                      />
                    ) : null}
                  </button>
                )}
              </li>
            ))}
          </ul>
          {media.length > 1 ? <Arrows onMove={move} /> : null}
          {lens !== null && item?.kind === 'photo' ? <ZoomPane url={item.url} lens={lens} /> : null}
        </div>
        {media.length > 1 ? (
          <p aria-live="polite" className="text-center text-sm text-stone-600">
            {t('gallery.position', { number: current + 1, total: media.length })}
          </p>
        ) : null}
        <p className="hidden text-center text-xs text-stone-500 md:block">{t('gallery.hint')}</p>
      </div>
      {viewing ? (
        <GalleryViewer
          media={media}
          start={current}
          onClose={(last) => {
            select(last);
            setViewing(false);
          }}
        />
      ) : null}
    </div>
  );
}
