import { Suspense, lazy } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router-dom';
import { BrandMark } from '../../../shared/ui/brand-mark';
import { ButtonLink } from '../../../shared/ui/button';
import { Treat, treatKind } from '../../../shared/ui/illustrations';
import { Eyebrow, SectionHeading } from '../../../shared/ui/layout-kit';
import { ErrorState, LoadingSkeleton } from '../../../shared/ui/states';
import { CustomOrderBanner } from '../components/custom-order-banner';
import { ProductGrid } from '../components/product-grid';
import { useCategories, useProducts } from '../hooks/use-catalogue-queries';
import { DEFAULT_QUERY } from '../model/catalogue-query';

// La consulta de pedidos trae el validador y el formulario (zod y react-hook-form), que el resto del inicio no usa: se carga
// aparte, ya con la página a la vista, y deja su lugar reservado para que el contenido de abajo no salte al llegar
const TrackOrder = lazy(async () => ({
  default: (await import('../../orders/components/track-order')).TrackOrder,
}));

const NEWEST = { ...DEFAULT_QUERY, sort: 'newest' } as const;

const TRUST = ['madeToOrder', 'reserved', 'deposit'] as const;
const STEPS = ['choose', 'reserve', 'deposit'] as const;
const MARQUEE = ['cakes', 'cupcakes', 'cookies', 'bread', 'pies', 'custom'] as const;
const TILE_COLOURS = ['bg-butter', 'bg-blush', 'bg-pistachio', 'bg-sky', 'bg-caramel'] as const;

/** Cinta de rótulos que recorre la página; la animación se detiene para quien pide menos movimiento. */
function Marquee() {
  const { t } = useTranslation();
  const words = MARQUEE.map((key) => t(`home.marquee.${key}`));
  const row = (hidden: boolean) => (
    <ul
      className="flex shrink-0 items-center gap-8 pr-8"
      aria-hidden={hidden || undefined}
      data-marquee-row
    >
      {words.map((word) => (
        <li key={word} className="flex items-center gap-8 whitespace-nowrap">
          <span className="font-display text-2xl italic text-stone-50">{word}</span>
          <span className="text-butter" aria-hidden="true">
            ✦
          </span>
        </li>
      ))}
    </ul>
  );
  return (
    <div className="overflow-hidden border-y-2 border-stone-900 bg-accent py-3">
      <div className="flex w-max animate-marquee motion-reduce:animate-none">
        {row(false)}
        {row(true)}
      </div>
    </div>
  );
}

export function HomePage() {
  const { t } = useTranslation();
  const categories = useCategories();
  const newest = useProducts(NEWEST, 4);
  // Quien acaba de borrar su cuenta llega aquí ya sin sesión: hay que decirle que se hizo
  const arrival: unknown = useLocation().state;
  const erased = typeof arrival === 'object' && arrival !== null && 'accountErased' in arrival;

  return (
    <div className="space-y-20 md:space-y-24">
      {erased ? (
        <output className="block rounded-control bg-white px-4 py-3 font-medium text-stone-900">
          {t('account.erased')}
        </output>
      ) : null}
      <section className="relative grid items-center gap-8 overflow-hidden rounded-card border-2 border-stone-900 bg-butter p-6 shadow-pop-lg md:grid-cols-[1.15fr_1fr] md:gap-10 md:p-12">
        <div>
          <Eyebrow className="text-accent-strong">{t('home.eyebrow')}</Eyebrow>
          <h1 className="mt-3 text-3xl leading-[1.1] text-stone-950 md:text-5xl">
            {t('home.title')}
          </h1>
          <p className="mt-5 max-w-xl text-lg text-stone-800">{t('home.subtitle')}</p>
          <div className="mt-8 flex flex-wrap items-center gap-x-6 gap-y-3">
            <ButtonLink to="/catalogue">{t('home.cta')}</ButtonLink>
            <p className="text-sm font-medium text-stone-800">{t('home.heroNote')}</p>
          </div>
        </div>
        {/* El emblema ocupa el lugar de la antigua ilustración: cuadrado, centrado y sin pasar de su tamaño útil */}
        <BrandMark
          variant="emblem"
          label={t('common.appName')}
          className="mx-auto aspect-square w-full max-w-72 md:max-w-sm"
        />
      </section>

      <div className="-mx-4 md:-mx-6">
        <Marquee />
      </div>

      <section aria-label={t('home.eyebrow')}>
        <ul className="grid gap-4 md:grid-cols-3">
          {TRUST.map((key, index) => (
            <li key={key} className="sticker flex gap-4 rounded-card bg-white p-5">
              <span
                aria-hidden="true"
                className="grid size-10 shrink-0 place-items-center rounded-full bg-stone-900 font-display text-lg text-butter"
              >
                {index + 1}
              </span>
              <div>
                <p className="font-display text-lg font-semibold text-stone-900">
                  {t(`home.trust.${key}.title`)}
                </p>
                <p className="mt-1 text-sm text-stone-600">{t(`home.trust.${key}.text`)}</p>
              </div>
            </li>
          ))}
        </ul>
      </section>

      <Suspense fallback={<div className="min-h-80" aria-hidden="true" />}>
        <TrackOrder />
      </Suspense>

      {categories.data === undefined || categories.data.length === 0 ? null : (
        <section aria-labelledby="home-categories" className="space-y-6">
          <SectionHeading
            id="home-categories"
            eyebrow={t('home.categoriesEyebrow')}
            title={t('home.categories')}
          />
          <ul className="grid grid-cols-2 gap-4 md:grid-cols-3">
            {categories.data.map((category, index) => (
              <li key={category.idCategory}>
                <Link
                  to={`/catalogue?category=${category.idCategory}`}
                  className={`group flex min-h-40 flex-col justify-between rounded-card border-2 border-stone-900 p-4 transition duration-150 hover:-translate-x-0.5 hover:-translate-y-0.5 hover:shadow-pop-lg ${TILE_COLOURS[index % TILE_COLOURS.length] ?? 'bg-butter'}`}
                >
                  <Treat
                    kind={treatKind(category.name)}
                    className="size-24 transition-transform duration-300 group-hover:-rotate-6 group-hover:scale-110"
                  />
                  <span className="text-xs font-semibold uppercase tracking-[0.18em] text-stone-900">
                    {category.name} <span aria-hidden="true">→</span>
                  </span>
                </Link>
              </li>
            ))}
          </ul>
        </section>
      )}

      <section aria-labelledby="home-newest" className="space-y-6">
        <SectionHeading
          id="home-newest"
          eyebrow={t('home.newestEyebrow')}
          title={t('home.newest')}
          link={{ to: '/catalogue?sort=newest', label: t('home.viewAll') }}
        />
        {newest.isPending ? <LoadingSkeleton variant="grid" count={4} /> : null}
        {newest.isError ? (
          <ErrorState error={newest.error} onRetry={() => void newest.refetch()} />
        ) : null}
        {newest.data === undefined ? null : <ProductGrid products={newest.data.items} />}
      </section>

      <CustomOrderBanner />

      <section
        aria-labelledby="home-how"
        className="rounded-card border-2 border-stone-900 bg-stone-900 p-6 text-stone-50 md:p-12"
      >
        <Eyebrow className="text-butter">{t('home.howEyebrow')}</Eyebrow>
        <h2 id="home-how" className="mt-1 text-3xl text-white md:text-4xl">
          {t('home.howTitle')}
        </h2>
        <ol className="mt-8 grid gap-8 md:grid-cols-3">
          {STEPS.map((key, index) => (
            <li key={key} className="flex gap-4">
              <span
                aria-hidden="true"
                className="font-display text-6xl font-semibold italic leading-none text-butter"
              >
                {index + 1}
              </span>
              <div>
                <p className="font-display text-xl font-semibold text-white">
                  {t(`home.steps.${key}.title`)}
                </p>
                <p className="mt-1 text-sm text-stone-300">{t(`home.steps.${key}.text`)}</p>
              </div>
            </li>
          ))}
        </ol>
      </section>
    </div>
  );
}
