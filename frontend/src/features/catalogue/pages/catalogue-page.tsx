import { useTranslation } from 'react-i18next';
import { PageHeader } from '../../../shared/ui/layout-kit';
import { Pagination } from '../../../shared/ui/pagination';
import { EmptyState, ErrorState, LoadingSkeleton } from '../../../shared/ui/states';
import { Button } from '../../../shared/ui/button';
import { CatalogueFilters } from '../components/catalogue-filters';
import { ProductGrid } from '../components/product-grid';
import { useCategories, useProducts } from '../hooks/use-catalogue-queries';
import { useCatalogueSearch } from '../hooks/use-catalogue-search';
import { PAGE_SIZE, hasActiveFilters, pageCount } from '../model/catalogue-query';

type ProductsData = NonNullable<ReturnType<typeof useProducts>['data']>;

/** Lista de resultados con su paginación, o el aviso de que no hay coincidencias. */
function Results({
  data,
  placeholder,
  filtered,
  page,
  onClear,
  onPage,
}: Readonly<{
  data: ProductsData;
  placeholder: boolean;
  filtered: boolean;
  page: number;
  onClear: () => void;
  onPage: (page: number) => void;
}>) {
  const { t } = useTranslation();
  if (data.items.length === 0) {
    return (
      <EmptyState
        title={t('catalogue.emptyTitle')}
        text={t('catalogue.emptyText')}
        action={
          filtered ? (
            <Button variant="secondary" onClick={onClear}>
              {t('catalogue.clearFilters')}
            </Button>
          ) : undefined
        }
      />
    );
  }
  return (
    <div
      aria-busy={placeholder}
      className={placeholder ? 'opacity-60 transition-opacity' : 'transition-opacity'}
    >
      <p className="mb-6 text-sm font-medium text-stone-600">
        {t('catalogue.results', { count: data.total })}
      </p>
      <ProductGrid products={data.items} />
      <Pagination page={page} pages={pageCount(data.total)} onChange={onPage} />
    </div>
  );
}

export function CataloguePage() {
  const { t } = useTranslation();
  const { query, setFilter, setPage, clear } = useCatalogueSearch();
  const categories = useCategories();
  const products = useProducts(query);

  return (
    <div className="space-y-8">
      <PageHeader
        eyebrow={t('catalogue.eyebrow')}
        title={t('catalogue.title')}
        subtitle={t('catalogue.subtitle')}
      />

      <CatalogueFilters
        query={query}
        categories={categories.data ?? []}
        categoriesLoading={categories.isPending}
        onChange={setFilter}
        onClear={clear}
      />

      <section aria-live="polite">
        {/* Las tarjetas son h3: este título (solo para lectores de pantalla) evita saltar de h1 a h3 */}
        <h2 className="sr-only">{t('catalogue.resultsHeading')}</h2>
        {products.isPending ? <LoadingSkeleton variant="grid" count={PAGE_SIZE} /> : null}
        {products.isError ? (
          <ErrorState error={products.error} onRetry={() => void products.refetch()} />
        ) : null}
        {products.data === undefined ? null : (
          <Results
            data={products.data}
            placeholder={products.isPlaceholderData}
            filtered={hasActiveFilters(query)}
            page={query.page}
            onClear={clear}
            onPage={setPage}
          />
        )}
      </section>
    </div>
  );
}
