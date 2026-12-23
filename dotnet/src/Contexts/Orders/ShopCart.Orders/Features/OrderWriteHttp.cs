using Microsoft.AspNetCore.Http;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Orders.Features;

internal static class OrderWriteHttp
{
    public static IResult Failed(HttpContext context, DomainError error) =>
        error.Code == "NOT_FOUND"
            ? ApiResults.NotFound(context, error.Message)
            : ApiResults.Failure(context, StatusCodes.Status422UnprocessableEntity, error.Code, error.Message);
}
