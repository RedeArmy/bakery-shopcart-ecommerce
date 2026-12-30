namespace ShopCart.Migrator.Database;

/// <summary>Lo que el servidor dice de su propio arranque.</summary>
internal sealed record ServerStartup(bool CollationChangeStarted, bool CollationChangeFinished, string ServerCollation, int UptimeSeconds)
{
    // Un servidor joven con otro collation puede estar a punto de empezar el cambio. Pasada la gracia se asume que está así a propósito
    private const int GraceSeconds = 120;

    /// <summary>
    /// Un servidor recién creado con <c>MSSQL_COLLATION</c> acepta conexiones y ejecuta después el cambio de collation por defecto. Crear
    /// una base en esa ventana hace fallar el cambio (error 3434) y el servidor se detiene. Solo su registro dice que terminó.
    /// </summary>
    public bool IsInitialising =>
        (CollationChangeStarted && !CollationChangeFinished)
        || (!string.Equals(ServerCollation, ProjectDatabase.Collation, StringComparison.OrdinalIgnoreCase) && UptimeSeconds < GraceSeconds);
}
