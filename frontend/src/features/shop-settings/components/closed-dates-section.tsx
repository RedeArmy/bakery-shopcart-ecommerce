import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../../shared/api';
import { Button } from '../../../shared/ui/button';
import { TextField } from '../../../shared/ui/fields';
import { useCloseDate, useClosedDates, useReopenDate } from '../hooks/use-closed-dates';

/** Feriados y vacaciones: las fechas en que no se entrega ni se recoge, además de los días de la semana. */
export function ClosedDatesSection() {
  const { t } = useTranslation();
  const query = useClosedDates();
  const close = useCloseDate();
  const reopen = useReopenDate();
  const [date, setDate] = useState('');
  const [reason, setReason] = useState('');
  const failure = query.error ?? close.error ?? reopen.error;

  return (
    <section
      aria-labelledby="closed-dates-title"
      className="space-y-4 rounded-card border border-stone-200 bg-white p-4"
    >
      <h2 id="closed-dates-title" className="font-display text-xl text-stone-900">
        {t('shopSettings.closed.title')}
      </h2>
      <p className="text-sm text-stone-700">{t('shopSettings.closed.intro')}</p>
      <form
        className="grid items-end gap-4 sm:grid-cols-[1fr_2fr_auto]"
        onSubmit={(event) => {
          event.preventDefault();
          close.mutate(
            { date, reason },
            {
              onSuccess: () => {
                setDate('');
                setReason('');
              },
            },
          );
        }}
      >
        <TextField
          label={t('shopSettings.closed.date')}
          type="date"
          value={date}
          onChange={(event) => {
            setDate(event.target.value);
          }}
        />
        <TextField
          label={t('shopSettings.closed.reason')}
          maxLength={100}
          value={reason}
          onChange={(event) => {
            setReason(event.target.value);
          }}
        />
        <Button type="submit" disabled={date === ''} loading={close.isPending}>
          {t('shopSettings.closed.add')}
        </Button>
      </form>
      {failure ? (
        <p role="alert" className="rounded-control bg-red-50 px-4 py-3 text-sm text-red-900">
          {errorMessage(failure)}
        </p>
      ) : null}
      {query.data?.dates.length === 0 ? (
        <p className="text-sm text-stone-700">{t('shopSettings.closed.none')}</p>
      ) : null}
      <ul className="divide-y divide-stone-200">
        {query.data?.dates.map((closed) => (
          <li key={closed.date} className="flex flex-wrap items-center justify-between gap-3 py-3">
            <div>
              <p className="font-medium text-stone-900">
                {closed.date}
                {closed.reason === null ? null : ` · ${closed.reason}`}
              </p>
              {closed.orders > 0 ? (
                <p className="text-sm text-amber-900">
                  {t('shopSettings.closed.orders', { count: closed.orders })}
                </p>
              ) : null}
            </div>
            <Button
              variant="ghost"
              aria-label={t('shopSettings.closed.reopenDate', { date: closed.date })}
              onClick={() => {
                reopen.mutate(closed.date);
              }}
            >
              {t('shopSettings.closed.reopen')}
            </Button>
          </li>
        ))}
      </ul>
    </section>
  );
}
