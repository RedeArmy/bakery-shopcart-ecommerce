import { useTranslation } from 'react-i18next';
import { MaintenanceList } from '../../../shared/ui/maintenance-list';
import { BankAccountCard } from '../components/bank-account-card';
import { BankAccountForm } from '../components/bank-account-form';
import { useAdminBankAccounts } from '../hooks/use-bank-account-admin';

/**
 * Mantenimiento de las cuentas donde los clientes depositan. Quitar una la desactiva: los pagos ya hechos la conservan. El
 * depósito se sigue ofreciendo aunque no quede ninguna activa, así que se avisa.
 */
export function BankAccountsPage() {
  const { t } = useTranslation();
  const query = useAdminBankAccounts();
  const noneActive =
    query.data !== undefined &&
    query.data.length > 0 &&
    query.data.every((account) => account.isActive === false);
  return (
    <div className="space-y-4">
      {noneActive ? (
        <output className="block rounded-control bg-amber-50 px-4 py-3 text-sm text-amber-900">
          {t('bankAccounts.noneActive')}
        </output>
      ) : null}
      <MaintenanceList
        title={t('bankAccounts.title')}
        intro={t('bankAccounts.intro')}
        addLabel={t('bankAccounts.add')}
        emptyTitle={t('bankAccounts.emptyTitle')}
        emptyText={t('bankAccounts.emptyText')}
        query={query}
        renderItem={(account) => <BankAccountCard key={account.idBankAccount} account={account} />}
        renderForm={(done) => <BankAccountForm onDone={done} />}
      />
    </div>
  );
}
