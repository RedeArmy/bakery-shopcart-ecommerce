import { useTranslation } from 'react-i18next';
import { BrandMark } from '../../shared/ui/brand-mark';
import { Awning } from '../../shared/ui/layout-kit';
import { LoadingSkeleton } from '../../shared/ui/states';

/**
 * Lo que se ve mientras llega el código de la primera pantalla (las rutas se cargan al visitarlas). Sin esto el router
 * dejaría la página en blanco hasta que el archivo termine de bajar.
 */
export function Splash() {
  const { t } = useTranslation();
  return (
    <div>
      <Awning />
      <div className="mx-auto max-w-[1200px] px-4 py-10 md:px-6">
        <div className="mb-8 flex items-center gap-3">
          <BrandMark variant="symbol" className="size-12 shrink-0" />
          <p className="font-display text-4xl font-semibold italic text-stone-900">
            {t('common.appName')}
          </p>
        </div>
        <LoadingSkeleton count={5} />
      </div>
    </div>
  );
}
