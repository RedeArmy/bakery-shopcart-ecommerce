import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import type { components } from '../../../shared/api/generated/schema';
import { formatMoney } from '../../../shared/lib/money/money';
import { Badge } from '../../../shared/ui/badge';
import { Price } from '../../../shared/ui/price';
import { ProductImage } from '../../../shared/ui/product-image';
import { stockState } from '../model/catalogue-query';

type ProductSummary = components['schemas']['ProductSummary'];

export function ProductCard({ product }: Readonly<{ product: ProductSummary }>) {
  const { t } = useTranslation();
  const state = product.available === undefined ? 'ok' : stockState(product.available);
  const sameBounds = product.minPrice === product.maxPrice;

  return (
    <article>
      <Link to={`/catalogue/${product.idProduct}`} className="group block">
        <div className="relative">
          <ProductImage
            url={product.primaryImageUrl}
            name={product.name}
            category={product.categoryName}
            className="transition duration-150 group-hover:-translate-x-0.5 group-hover:-translate-y-0.5 group-hover:shadow-pop"
          />
          {state === 'soldOut' ? (
            <span className="absolute left-2 top-2">
              <Badge tone="danger">{t('catalogue.soldOut')}</Badge>
            </span>
          ) : null}
          {state === 'low' ? (
            <span className="absolute left-2 top-2">
              <Badge tone="warning">{t('catalogue.lowStock')}</Badge>
            </span>
          ) : null}
        </div>
        {product.categoryName === undefined ? null : (
          <p className="mt-3 text-[0.6875rem] font-semibold uppercase tracking-[0.18em] text-stone-500">
            {product.categoryName}
          </p>
        )}
        <h3 className="mt-0.5 font-display text-xl leading-snug text-stone-900 group-hover:text-accent">
          {product.name}
        </h3>
        <p className="mt-1 text-lg font-semibold text-stone-900">
          {sameBounds ? (
            <Price amount={product.minPrice} />
          ) : (
            t('catalogue.from', { price: formatMoney(product.minPrice) })
          )}
        </p>
        {product.leadTimeDays === undefined || product.leadTimeDays === 0 ? null : (
          <p className="text-xs text-stone-500">
            {t('catalogue.leadTime', { count: product.leadTimeDays })}
          </p>
        )}
      </Link>
    </article>
  );
}
