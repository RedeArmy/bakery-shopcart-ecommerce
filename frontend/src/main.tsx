// Primero: fija cómo Zod valida antes de que se cree ningún esquema (sin `eval`, por la política de contenido)
import './shared/lib/zod-config';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { AppProviders } from './app/providers';
import './index.css';
import './shared/i18n';
import { watchUncaughtErrors } from './shared/lib/report-error';

watchUncaughtErrors();

const container = document.getElementById('root');
if (container === null) throw new Error('Root element #root not found');

createRoot(container).render(
  <StrictMode>
    <AppProviders />
  </StrictMode>,
);
