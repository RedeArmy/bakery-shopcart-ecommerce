/** Recursos construidos que la página carga al abrir: scripts, módulos precargados y hojas de estilo de dist/assets. */
export function initialAssets(html: string): string[] {
  const found: string[] = [];
  const reference = /<(?:script|link)\b[^>]*?\b(?:src|href)="\/(assets\/[^"]+)"[^>]*>/g;
  for (const match of html.matchAll(reference)) {
    const path = match[1];
    if (path !== undefined) found.push(path);
  }
  return found;
}

export function formatKibibytes(bytes: number): string {
  return (bytes / 1024).toFixed(1);
}
