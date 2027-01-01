import { zodResolver } from '@hookform/resolvers/zod';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../../shared/api';
import { Button } from '../../../shared/ui/button';
import { TextField } from '../../../shared/ui/fields';
import { fieldError } from '../../auth/components/auth-layout';
import { useShopSettings, useUpdateShopSettings } from '../hooks/use-shop-settings';
import type { ShopSettings } from '../hooks/use-shop-settings';
import { RANGES, settingsSchema } from '../model/schema';
import type { SettingsValues } from '../model/schema';

const FIELDS: readonly (keyof SettingsValues)[] = [
  'shippingCost',
  'freeShippingFrom',
  'reservationMinutes',
  'depositReservationHours',
  'minDepositHours',
  'rejectionGraceHours',
  'maxDepositAttempts',
  'maxDeliveryDaysAhead',
  'maxOpenCashOrders',
];

const valuesOf = (settings: ShopSettings): SettingsValues =>
  Object.fromEntries(FIELDS.map((name) => [name, String(settings[name])])) as SettingsValues;

function SettingsForm({ settings }: Readonly<{ settings: ShopSettings }>) {
  const { t } = useTranslation();
  const update = useUpdateShopSettings();
  const {
    register,
    handleSubmit,
    formState: { errors },
  } = useForm<SettingsValues>({
    resolver: zodResolver(settingsSchema),
    defaultValues: valuesOf(settings),
  });

  const hint = (name: keyof SettingsValues): string =>
    name in RANGES
      ? t('shopSettings.range', {
          min: RANGES[name as keyof typeof RANGES][0],
          max: RANGES[name as keyof typeof RANGES][1],
        })
      : t('shopSettings.amountHint');

  return (
    <form
      onSubmit={(event) =>
        void handleSubmit((values) => {
          update.mutate(values);
        })(event)
      }
      noValidate
      className="space-y-4 rounded-card border border-stone-200 bg-white p-4"
    >
      <div className="grid gap-4 sm:grid-cols-2">
        {FIELDS.map((name) => (
          <TextField
            key={name}
            label={t(`shopSettings.fields.${name}`)}
            hint={hint(name)}
            error={fieldError(t, errors[name]?.message)}
            inputMode={name in RANGES ? 'numeric' : 'decimal'}
            {...register(name)}
          />
        ))}
      </div>
      {update.isError ? (
        <p role="alert" className="rounded-control bg-red-50 px-4 py-3 text-sm text-red-900">
          {errorMessage(update.error)}
        </p>
      ) : null}
      {update.isSuccess ? (
        <p
          role="status"
          className="rounded-control bg-emerald-50 px-4 py-3 text-sm text-emerald-900"
        >
          {t('shopSettings.saved')}
        </p>
      ) : null}
      <Button type="submit" loading={update.isPending}>
        {t('shopSettings.save')}
      </Button>
    </form>
  );
}

/** El administrador ajusta el envío y los plazos de pago; los pedidos ya hechos no cambian. */
export function ShopSettingsPage() {
  const { t } = useTranslation();
  const query = useShopSettings();
  return (
    <section className="space-y-4">
      <h1 className="font-display text-2xl text-stone-900">{t('shopSettings.title')}</h1>
      <p className="text-stone-700">{t('shopSettings.intro')}</p>
      {query.isError ? <p role="alert">{errorMessage(query.error)}</p> : null}
      {query.isPending ? <p role="status">{t('common.loading')}</p> : null}
      {query.data === undefined ? null : <SettingsForm settings={query.data} />}
    </section>
  );
}
