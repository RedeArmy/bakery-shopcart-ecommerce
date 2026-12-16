namespace ShopCart.Branches.Features.ListBranches;

/// <summary>Una sucursal de recogida tal como la publica el contrato (<c>Branch</c> en openapi.yaml).</summary>
public sealed record BranchResponse(
    int IdBranch,
    string Name,
    string Line1,
    string Municipality,
    string Department,
    string? Phone,
    string? OpeningHours,
    bool IsActive,
    int OpenOrders);
