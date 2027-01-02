import { zodResolver } from '@hookform/resolvers/zod';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../../shared/api';
import { Button } from '../../../shared/ui/button';
import { CheckboxField, TextField } from '../../../shared/ui/fields';
import { fieldError } from '../../auth/components/auth-layout';
import { ClosedDatesSection } from '../components/closed-dates-section';
import { useShopSettings, useUpdateShopSettings } from '../hooks/use-shop-settings';
import type { ShopSettings } from '../hooks/use-shop-settings';
import { RANGES, settingsSchema } from '../model/schema';
import type { SettingsValues } from '../model/schema';

const FIELDS: readonly Exclude<keyof SettingsValues, 'closedWeekdays'>[] = [
  'reservationMinutes',
  'depositReservationHours',
  'minDepositHours',
  'rejectionGraceHours',
  'maxDepositAttempts',
  'maxDeliveryDaysAhead',
  'maxOpenCashOrders',
  'maxCashOrderUnits',
  'maxCashDaysAhead',
  'maxOrdersPerDay',
];

const WEEKDAYS = ['1', '2', '3', '4', '5', '6', '7'] as const;

const valuesOf = (settings: ShopSettings): SettingsValues => ({
  ...(Object.fromEntries(FIELDS.map((name) => [name, String(settings[name])])) as Omit<
    SettingsValues,
    'closedWeekdays'
  >),
  closedWeekdays: settings.closedWeekdays.map(String),
});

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
            hint={t('shopSettings.range', { min: RANGES[name][0], max: RANGES[name][1] })}
            error={fieldError(t, errors[name]?.message)}
            inputMode="numeric"
            {...register(name)}
          />
        ))}
      </div>
      <fieldset className="space-y-2">
        <legend className="font-medium text-stone-900">{t('shopSettings.closedWeekdays')}</legend>
        <div className="flex flex-wrap gap-x-5 gap-y-2">
          {WEEKDAYS.map((day) => (
            <CheckboxField
              key={day}
              id={`closed-weekday-${day}`}
              label={t(`shopSettings.weekdays.${day}`)}
              value={day}
              {...register('closedWeekdays')}
            />
          ))}
        </div>
        {errors.closedWeekdays ? (
          <p role="alert" className="text-sm text-red-900">
            {t('shopSettings.validation.weekdays')}
          </p>
        ) : null}
      </fieldset>
      {update.isError ? (
        <p role="alert" className="rounded-control bg-red-50 px-4 py-3 text-sm text-red-900">
          {errorMessage(update.error)}
        </p>
      ) : null}
      {update.isSuccess ? (
        <output className="block rounded-control bg-emerald-50 px-4 py-3 text-sm text-emerald-900">
          {t('shopSettings.saved')}
        </output>
      ) : null}
      <Button type="submit" loading={update.isPending}>
        {t('shopSettings.save')}
      </Button>
    </form>
  );
}

/** El administrador ajusta los plazos de pago y los límites de los pedidos; los pedidos ya hechos no cambian. */
export function ShopSettingsPage() {
  const { t } = useTranslation();
  const query = useShopSettings();
  return (
    <section className="space-y-4">
      <h1 className="font-display text-2xl text-stone-900">{t('shopSettings.title')}</h1>
      <p className="text-stone-700">{t('shopSettings.intro')}</p>
      {query.isError ? <p role="alert">{errorMessage(query.error)}</p> : null}
      {query.isPending ? <output className="block">{t('common.loading')}</output> : null}
      {query.data === undefined ? null : <SettingsForm settings={query.data} />}
      <ClosedDatesSection />
    </section>
  );
}
