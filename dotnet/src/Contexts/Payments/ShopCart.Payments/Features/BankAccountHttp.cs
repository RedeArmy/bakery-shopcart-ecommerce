using Microsoft.AspNetCore.Http;
using ShopCart.Payments.Domain;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Payments.Features;

/// <summary>Cuerpo de respuesta de las escrituras (openapi.yaml).</summary>
public sealed record BankAccountIdResponse(int IdBankAccount);

/// <summary>Lo que comparten los endpoints: el cuerpo y cómo se responde un fallo.</summary>
internal static class BankAccountHttp
{
    public static BankAccountDetails ReadDetails(BodyReader body)
    {
        var bankName = body.RequiredText("bankName", 80);
        var accountType = body.RequiredText("accountType", 12);
        if (accountType is not (BankAccountRules.Checking or BankAccountRules.Savings))
        {
            body.Fail("accountType", "accountType must be Checking or Savings");
        }

        return new BankAccountDetails(
            bankName,
            accountType,
            body.RequiredText("accountNumber", 30),
            body.RequiredText("holderName", 120),
            body.OptionalText("instructions", 300),
            body.OptionalFlag("isActive") ?? true);
    }

    public static IResult Failed(HttpContext context, DomainError error)
    {
        var status = error.Code switch
        {
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            "CONFLICT" or "BANK_ACCOUNT_REMOVED" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity,
        };
        return ApiResults.Failure(context, status, error.Code, error.Message);
    }
}
