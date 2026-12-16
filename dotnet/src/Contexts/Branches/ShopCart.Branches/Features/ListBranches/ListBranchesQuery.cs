namespace ShopCart.Branches.Features.ListBranches;

/// <param name="IncludeInactive">Solo la administración ve también las sucursales desactivadas.</param>
public sealed record ListBranchesQuery(bool IncludeInactive = false);
