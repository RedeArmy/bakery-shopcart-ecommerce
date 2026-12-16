namespace ShopCart.Audit.Features.QueryAuditLog;

/// <summary>Los filtros ya validados de la bitácora. <c>From</c> es inclusivo y <c>To</c> exclusivo, ambos en UTC.</summary>
public sealed record QueryAuditLogQuery(string? Module, string? EntityKey, DateTime? From, DateTime? To, int Page, int Size);
