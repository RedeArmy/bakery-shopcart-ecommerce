import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router-dom';
import { TERMS_VERSION } from '../../../shared/legal/version';
import { LEGAL_DOCUMENTS, isLegalSlug } from '../model/documents';

export function LegalPage() {
  const { t } = useTranslation();
  const { doc } = useParams();

  if (!isLegalSlug(doc)) {
    return (
      <p>
        <Link to="/" className="underline">
          {t('legal.unknown')}
        </Link>
      </p>
    );
  }

  const content = LEGAL_DOCUMENTS[doc];
  return (
    <article className="mx-auto max-w-2xl space-y-8">
      <header>
        <h1 className="text-4xl text-stone-900">{content.title}</h1>
        <p className="mt-2 text-sm text-stone-600">
          {t('legal.version', { version: TERMS_VERSION })}
        </p>
      </header>
      {content.sections.map((section) => (
        <section key={section.heading} className="space-y-3">
          <h2 className="text-2xl text-stone-900">{section.heading}</h2>
          {section.paragraphs.map((paragraph) => (
            <p key={paragraph} className="text-stone-700">
              {paragraph}
            </p>
          ))}
        </section>
      ))}
    </article>
  );
}
