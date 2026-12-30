namespace ShopCart.Migrator.Scripts;

/// <summary>Última aplicación correcta de un script, tal como quedó en <c>SchemaVersion</c>.</summary>
public sealed record AppliedScript(ScriptType Type, int Number, string FileName, string Checksum);

/// <summary>Decide qué falta por ejecutar y rechaza los cambios peligrosos. No toca la base de datos.</summary>
internal static class MigrationPlan
{
    public static IReadOnlyList<ScriptFile> Pending(IReadOnlyList<ScriptFile> scripts, IReadOnlyList<AppliedScript> applied) =>
        [.. PendingMigrations(scripts, applied), .. PendingSeeds(scripts, applied)];

    /// <summary>Lo que impide decir que la base coincide con los archivos: scripts pendientes o deriva.</summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<ScriptFile> scripts, IReadOnlyList<AppliedScript> applied)
    {
        try
        {
            return [.. Pending(scripts, applied).Select(script => $"{script.FileName} is pending")];
        }
        catch (MigrationException refused)
        {
            return [$"{refused.Code}: {refused.Message}"];
        }
    }

    private static List<ScriptFile> PendingMigrations(IReadOnlyList<ScriptFile> scripts, IReadOnlyList<AppliedScript> applied)
    {
        var migrations = scripts.Where(script => script.Type == ScriptType.V).ToList();
        var done = applied.Where(item => item.Type == ScriptType.V).ToDictionary(item => item.Number);
        var onDisk = migrations.Select(script => script.Number).ToHashSet();
        if (done.Values.FirstOrDefault(item => !onDisk.Contains(item.Number)) is { } missing)
        {
            throw new MigrationException("MIGRATION_MISSING", $"{missing.FileName} was applied but its file no longer exists");
        }

        var highest = done.Keys.DefaultIfEmpty(0).Max();
        var pending = new List<ScriptFile>();
        foreach (var script in migrations)
        {
            if (done.TryGetValue(script.Number, out var previous))
            {
                if (previous.Checksum != script.Checksum)
                {
                    throw new MigrationException("MIGRATION_DRIFT", $"{script.FileName} changed after it was applied. Migrations are immutable: write a new one");
                }
            }
            else if (script.Number < highest)
            {
                // Una migración nueva con número menor que otra ya aplicada rompería el orden reproducible
                throw new MigrationException("MIGRATION_OUT_OF_ORDER", $"{script.FileName} is older than V{highest:D4}, which is already applied");
            }
            else
            {
                pending.Add(script);
            }
        }

        return pending;
    }

    // Las semillas son idempotentes (MERGE): si cambian, se vuelven a ejecutar
    private static IEnumerable<ScriptFile> PendingSeeds(IReadOnlyList<ScriptFile> scripts, IReadOnlyList<AppliedScript> applied)
    {
        var done = applied.Where(item => item.Type == ScriptType.S).ToDictionary(item => item.Number, item => item.Checksum);
        return scripts.Where(script => script.Type == ScriptType.S && done.GetValueOrDefault(script.Number) != script.Checksum);
    }
}
