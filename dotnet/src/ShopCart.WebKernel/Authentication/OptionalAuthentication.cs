using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace ShopCart.WebKernel.Authentication;

/// <summary>
/// Rutas que sirven igual a una cuenta que a un visitante (el carrito): entra quien no presenta token, pero quien lo presenta tiene que
/// presentar uno válido. Es la regla de <c>optionalAuthenticate</c> de Express: un token vencido o mal formado no se toma por visitante.
/// </summary>
public static class OptionalAuthentication
{
    public static TBuilder AllowAnonymousButValidateTheToken<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder
            .AllowAnonymous()
            .AddEndpointFilter(async (invocation, next) =>
            {
                var context = invocation.HttpContext;
                return context.Request.Headers.ContainsKey("Authorization") && context.User.Identity?.IsAuthenticated != true
                    ? ApiResults.TokenInvalid(context)
                    : await next(invocation);
            });
}
