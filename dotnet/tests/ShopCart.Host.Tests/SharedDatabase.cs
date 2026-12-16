namespace ShopCart.Host.Tests;

/// <summary>
/// Un solo SQL Server con el esquema completo para todas las pruebas de base de datos: levantarlo y migrarlo tarda más que las
/// pruebas. Dentro de la colección las clases corren una tras otra, y cada una deja las tablas que usa como las necesita.
/// </summary>
[CollectionDefinition(Name)]
public sealed class SharedDatabase : ICollectionFixture<ShopCartDatabaseFixture>
{
    public const string Name = "database";
}
