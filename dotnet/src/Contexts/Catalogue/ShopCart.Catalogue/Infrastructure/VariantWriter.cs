using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ShopCart.Catalogue.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Catalogue.Infrastructure;

/// <summary>Lo que comparten las escrituras de las variantes.</summary>
internal sealed class VariantWriter(CatalogueDbContext database)
{
    public static readonly AuditSubject Variant = new("Products", "Variant");

    // El historial de precios se consulta en la bitácora por su propio módulo
    public static readonly AuditSubject Price = new("Prices", "Variant");

    public Task<Result<T>> RunAsync<T>(int actor, Func<CancellationToken, Task<Result<T>>> change, CancellationToken cancellationToken) =>
        database.RunAsAdministratorAsync(actor, CategoryRules.NotAdministrator, change, cancellationToken);

    public async Task<VariantRow?> LockAsync(int id, CancellationToken cancellationToken) =>
        (await database.Variants
            .FromSql($"SELECT * FROM dbo.Variants WITH (UPDLOCK, ROWLOCK) WHERE IDVariant = {id}")
            .AsTracking()
            .ToListAsync(cancellationToken))
        .SingleOrDefault();

    public Task<bool> SkuInUseAsync(string sku, int? except, CancellationToken cancellationToken) =>
        database.Variants.AnyAsync(variant => variant.Sku == sku && (except == null || variant.Id != except), cancellationToken);

    /// <summary>Guarda el cambio. Dos escrituras simultáneas pasan la comprobación del SKU: el índice único decide cuál gana.</summary>
    public async Task<bool> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return false;
        }
    }

    /// <summary>Reemplaza los atributos de la variante. Los nombres se comparten entre variantes y se crean al usarse.</summary>
    public async Task ReplaceAttributesAsync(int variantId, IReadOnlyList<VariantAttributeValue> attributes, CancellationToken cancellationToken)
    {
        await database.VariantAttributes.Where(row => row.VariantId == variantId).ExecuteDeleteAsync(cancellationToken);
        foreach (var attribute in attributes)
        {
            // HOLDLOCK: dos altas simultáneas del mismo nombre nuevo no chocan con el índice único
            var named = (await database.Attributes
                    .FromSql($"SELECT * FROM dbo.Attributes WITH (UPDLOCK, HOLDLOCK) WHERE Name = {attribute.Name}")
                    .ToListAsync(cancellationToken))
                .SingleOrDefault();
            if (named is null)
            {
                named = new AttributeRow { Name = attribute.Name };
                database.Attributes.Add(named);
                await database.SaveChangesAsync(cancellationToken);
            }

            database.VariantAttributes.Add(new VariantAttributeRow { VariantId = variantId, AttributeId = named.Id, Value = attribute.Value });
        }

        await database.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Los atributos como los anotaba el procedimiento: ordenados por nombre; nulo si no tiene ninguno.</summary>
    public async Task<IReadOnlyList<VariantAttributeValue>?> AttributesOfAsync(int variantId, CancellationToken cancellationToken)
    {
        var rows = await (
            from value in database.VariantAttributes
            join attribute in database.Attributes on value.AttributeId equals attribute.Id
            where value.VariantId == variantId
            orderby attribute.Name
            select new { attribute.Name, value.Value }).ToListAsync(cancellationToken);
        return rows.Count == 0 ? null : [.. rows.Select(row => new VariantAttributeValue(row.Name, row.Value))];
    }

    public void Record(int actor, AuditSubject subject, int id, string action, object? previous, object current) =>
        database.Record(actor, subject, id, action, previous, current);
}
