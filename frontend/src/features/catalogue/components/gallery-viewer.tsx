import { useEffect, useRef, useState } from 'react';
import type { PointerEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Button } from '../../../shared/ui/button';
import { photoSize } from '../../../shared/ui/product-image';
import { step } from '../model/gallery';
import type { Media } from '../model/gallery';
import { Arrows, Thumbnails, Video } from './gallery-parts';

/** La foto del visor: un clic la amplía y el ratón la recorre; con el dedo, ampliada, se arrastra. */
function PhotoZoom({ url, alt }: Readonly<{ url: string; alt: string }>) {
  const { t } = useTranslation();
  const [zoomed, setZoomed] = useState(false);
  const frame = useRef<HTMLDivElement>(null);

  const pan = (event: PointerEvent<HTMLElement>): void => {
    const box = frame.current;
    if (!zoomed || event.pointerType !== 'mouse' || box === null || box.clientWidth === 0) return;
    const bounds = box.getBoundingClientRect();
    box.scrollLeft =
      ((event.clientX - bounds.left) / bounds.width) * (box.scrollWidth - box.clientWidth);
    box.scrollTop =
      ((event.clientY - bounds.top) / bounds.height) * (box.scrollHeight - box.clientHeight);
  };

  return (
    <div ref={frame} className="size-full overflow-auto bg-white">
      <button
        type="button"
        aria-pressed={zoomed}
        aria-label={t(zoomed ? 'gallery.zoomOut' : 'gallery.zoomIn')}
        onClick={() => {
          setZoomed(!zoomed);
        }}
        onPointerMove={pan}
        className={`block ${zoomed ? 'h-[250%] w-[250%] cursor-zoom-out' : 'size-full cursor-zoom-in'}`}
      >
        <img src={photoSize(url, 'large')} alt={alt} className="size-full object-contain" />
      </button>
    </div>
  );
}

type Tab = Media['kind'];

/** El visor a pantalla completa, con fotos y videos en pestañas. Flechas del teclado para pasar y Escape para cerrar. */
export function GalleryViewer({
  media,
  start,
  onClose,
}: Readonly<{ media: readonly Media[]; start: number; onClose: (last: number) => void }>) {
  const { t } = useTranslation();
  const dialog = useRef<HTMLDialogElement>(null);
  const [index, setIndex] = useState(start);
  const item = media[index];

  useEffect(() => {
    const element = dialog.current;
    if (element === null || element.open) return;
    // Sin showModal (las pruebas) se abre sin modalidad, como la ventana común
    if (typeof element.showModal === 'function') element.showModal();
    else element.setAttribute('open', '');
  }, []);

  // En la ventana y no en el diálogo: al cambiar de foto desaparece el control que tenía el foco y la tecla ya no le llegaría
  useEffect(() => {
    const onKey = (event: KeyboardEvent): void => {
      const delta = { ArrowLeft: -1, ArrowRight: 1 }[event.key];
      // Con el foco en el video las flechas lo adelantan
      if (delta === undefined || event.target instanceof HTMLVideoElement) return;
      setIndex((shown) => {
        const same = media.filter((candidate) => candidate.kind === media[shown]?.kind);
        const next = same[step(same.indexOf(media[shown] as Media), delta, same.length)];
        return next === undefined ? shown : media.indexOf(next);
      });
    };
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
    };
  }, [media]);

  if (item === undefined) return null;
  const group = media.filter((candidate) => candidate.kind === item.kind);
  const position = group.indexOf(item);
  const show = (next: Media | undefined): void => {
    if (next !== undefined) setIndex(media.indexOf(next));
  };
  const move = (delta: number): void => {
    show(group[step(position, delta, group.length)]);
  };
  const tabs = (['photo', 'video'] as const).filter((kind) =>
    media.some((candidate) => candidate.kind === kind),
  );
  const label = (kind: Tab): string =>
    t(kind === 'photo' ? 'gallery.photos' : 'gallery.videos', {
      total: media.filter((candidate) => candidate.kind === kind).length,
    });

  return (
    <dialog
      ref={dialog}
      aria-label={t('gallery.viewer')}
      onCancel={(event) => {
        event.preventDefault();
        onClose(index);
      }}
      className="m-auto h-[94dvh] max-h-none w-[calc(100%-1rem)] max-w-6xl rounded-card border border-stone-200 bg-white p-0 shadow-xl backdrop:bg-stone-900/70"
    >
      <div className="flex h-full flex-col gap-3 p-3 md:p-5">
        <div className="flex items-center justify-between gap-3">
          <div className="flex gap-2">
            {tabs.map((kind) => (
              <Button
                key={kind}
                variant={kind === item.kind ? 'primary' : 'secondary'}
                aria-pressed={kind === item.kind}
                onClick={() => {
                  show(media.find((candidate) => candidate.kind === kind));
                }}
              >
                {label(kind)}
              </Button>
            ))}
          </div>
          <Button
            variant="ghost"
            onClick={() => {
              onClose(index);
            }}
          >
            {t('common.close')}
          </Button>
        </div>
        <div className="flex min-h-0 flex-1 flex-col gap-3 md:flex-row">
          <div className="relative min-h-0 min-w-0 flex-1">
            {item.kind === 'video' ? (
              <Video key={item.key} item={item} />
            ) : (
              <PhotoZoom key={item.key} url={item.url} alt={item.alt} />
            )}
            {group.length > 1 ? <Arrows onMove={move} /> : null}
          </div>
          <div className="space-y-3 md:w-40">
            <p className="text-sm text-stone-800">{item.alt}</p>
            <Thumbnails
              media={group}
              current={position}
              onSelect={(next) => {
                show(group[next]);
              }}
              className="flex gap-2 overflow-x-auto md:flex-wrap"
            />
          </div>
        </div>
      </div>
    </dialog>
  );
}
