import { useTranslation } from 'react-i18next';
import { BRAND, whatsappUrl } from '../../../shared/brand';
import { Eyebrow } from '../../../shared/ui/layout-kit';

const LINK =
  'inline-flex min-h-11 items-center rounded-control border-2 border-stone-900 px-5 text-sm font-semibold transition hover:-translate-y-0.5 hover:shadow-pop focus-visible:outline-2 focus-visible:outline-offset-2';

/** Invitación a pedir un diseño propio: el negocio vive de lo personalizado y esos pedidos se cierran por mensaje. */
export function CustomOrderBanner() {
  const { t } = useTranslation();
  return (
    <section
      aria-labelledby="home-custom"
      className="rounded-card border-2 border-stone-900 bg-blush p-6 shadow-pop-lg md:p-12 lg:flex lg:items-center lg:justify-between lg:gap-10"
    >
      <div className="max-w-xl">
        <Eyebrow className="text-accent-strong">{t('home.custom.eyebrow')}</Eyebrow>
        <h2 id="home-custom" className="mt-1 text-3xl text-stone-950 md:text-4xl">
          {t('home.custom.title')}
        </h2>
        <p className="mt-3 text-stone-800">{t('home.custom.text')}</p>
      </div>
      <div className="mt-6 flex flex-wrap gap-3 lg:mt-0 lg:shrink-0">
        <a
          href={whatsappUrl(t('home.custom.message'))}
          target="_blank"
          rel="noopener noreferrer"
          className={`${LINK} bg-stone-900 text-white`}
        >
          {t('home.custom.whatsapp')}
        </a>
        <a
          href={BRAND.instagramUrl}
          target="_blank"
          rel="noopener noreferrer"
          className={`${LINK} bg-white text-stone-900`}
        >
          {t('home.custom.instagram')}
        </a>
        <a
          href={BRAND.facebookUrl}
          target="_blank"
          rel="noopener noreferrer"
          className={`${LINK} bg-white text-stone-900`}
        >
          {t('home.custom.facebook')}
        </a>
      </div>
    </section>
  );
}
