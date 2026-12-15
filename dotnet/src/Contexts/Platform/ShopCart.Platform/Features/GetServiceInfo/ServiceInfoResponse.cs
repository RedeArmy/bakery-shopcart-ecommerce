namespace ShopCart.Platform.Features.GetServiceInfo;

public sealed record ServiceInfoResponse(string Name, string Version, string Runtime, DateTimeOffset ServerTime);
