// Comprueba que las cifras que los README citan (pruebas, procedimientos, operaciones...) coinciden con el repositorio.
// Una cifra escrita a mano envejece sin que nadie lo note; aquí cada una se cuenta de la fuente y se compara.

export interface FigurePattern {
  file: string;
  /** Debe tener un único grupo de captura con el número citado */
  regex: RegExp;
}

export interface FigureRule {
  label: string;
  /** Lo que de verdad hay en el repositorio */
  actual: number;
  patterns: readonly FigurePattern[];
}

/** Los problemas de una frase de un documento: no se leyó, ya no existe, o cita una cifra distinta de la real. */
function problemsOf(
  label: string,
  actual: number,
  { file, regex }: FigurePattern,
  documents: Readonly<Record<string, string>>,
): string[] {
  const text = documents[file];
  if (text === undefined) return [`${label}: ${file} was not read`];
  const cited = [...text.matchAll(new RegExp(regex.source, 'g'))].map((match) => Number(match[1]));
  if (cited.length === 0) {
    return [`${label}: ${file} no longer has the sentence ${String(regex)}`];
  }
  return cited
    .filter((value) => value !== actual)
    .map((value) => `${label}: ${file} says ${value} but the repository has ${actual}`);
}

/** Compara cada cifra citada con la real. Una frase que ya no existe también es un problema: la regla quedaría muda. */
export function checkFigures(
  documents: Readonly<Record<string, string>>,
  rules: readonly FigureRule[],
): string[] {
  return rules.flatMap((rule) =>
    rule.patterns.flatMap((pattern) => problemsOf(rule.label, rule.actual, pattern, documents)),
  );
}

/** Pruebas tSQLt: cada procedimiento `Test_<Clase>.[test ...]` es un caso (los SetUp no cuentan). */
export const countTsqltTests = (sql: string): number =>
  (sql.match(/^CREATE PROCEDURE Test_\w+\.\[test /gm) ?? []).length;

/** Vistas que quedan tras aplicar las migraciones en orden: las creadas menos las retiradas después. */
export function countViews(migrations: readonly string[]): number {
  // Se lee línea a línea y sin la sangría: una expresión con espacios opcionales al principio retrocede en exceso
  const statement = /^(CREATE VIEW|CREATE OR ALTER VIEW|DROP VIEW IF EXISTS|DROP VIEW) dbo\.(\w+)/;
  const views = new Set<string>();
  for (const line of migrations.flatMap((sql) => sql.split('\n'))) {
    const match = statement.exec(line.trimStart());
    if (match === null) continue;
    const [, verb = '', name = ''] = match;
    if (verb.startsWith('DROP')) views.delete(name);
    else views.add(name);
  }
  return views.size;
}

/** Operaciones del contrato: un verbo HTTP con la sangría de los métodos de una ruta. */
export const countOperations = (openapi: string): number =>
  (openapi.match(/^ {4}(get|post|put|patch|delete):\s*$/gm) ?? []).length;

/** Peticiones y aserciones de una colección de Postman (cada `pm.test(` es una aserción). */
export function countPostman(collection: { item: unknown[] }): {
  requests: number;
  assertions: number;
} {
  let requests = 0;
  let assertions = 0;
  const walk = (items: unknown[]): void => {
    for (const entry of items) {
      const node = entry as {
        item?: unknown[];
        request?: unknown;
        event?: { listen: string; script: { exec: string[] } }[];
      };
      if (node.item !== undefined) {
        walk(node.item);
        continue;
      }
      if (node.request === undefined) continue;
      requests += 1;
      for (const event of node.event ?? []) {
        if (event.listen === 'test')
          assertions += event.script.exec.join('\n').split('pm.test(').length - 1;
      }
    }
  };
  walk(collection.item);
  return { requests, assertions };
}
