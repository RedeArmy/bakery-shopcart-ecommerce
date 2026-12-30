// cspell:ignore skus ficticia larga
using System.Globalization;
using System.Text.RegularExpressions;
using ShopCart.Identity.Infrastructure;
using ShopCart.Migrator.Seeding;
using Shouldly;

namespace ShopCart.Migrator.Tests;

public sealed partial class DemoDataTests
{
    private static readonly DemoProduct[] Products = [.. DemoCatalogueData.Categories.SelectMany(category => category.Products)];
    private static readonly DemoVariant[] Variants = [.. Products.SelectMany(product => product.Variants)];

    [Fact]
    public void Has_the_six_categories_of_the_design_and_about_sixty_products()
    {
        DemoCatalogueData.Categories.Length.ShouldBe(6);
        Products.Length.ShouldBe(60);
        Variants.Sum(variant => variant.Stock).ShouldBe(6070);
    }

    [Fact]
    public void Has_unique_skus_and_names_that_fit_their_columns()
    {
        Variants.Select(variant => variant.Sku).ShouldBeUnique();
        foreach (var category in DemoCatalogueData.Categories)
        {
            category.Name.Length.ShouldBeLessThanOrEqualTo(80);
            category.Products.Select(product => product.Name).ShouldBeUnique();
        }

        Variants.ShouldAllBe(variant => variant.Sku.Length <= 40 && variant.Size.Length <= 60 && variant.Stock >= 0);
        Products.ShouldAllBe(product => product.Name.Length <= 150 && product.Description.Length <= 1000);
    }

    [Fact]
    public void Writes_every_amount_as_text_with_two_decimals()
    {
        string[] amounts = [.. Variants.Select(variant => variant.Price), .. DemoCatalogueData.Coupons.SelectMany(coupon => new[] { coupon.Value, coupon.MinimumAmount })];

        amounts.ShouldAllBe(amount => Money().IsMatch(amount));
    }

    // El empaque que toma la existencia de otro no tiene la suya y va después del que la guarda
    [Fact]
    public void A_shared_packaging_draws_from_an_earlier_variant_of_its_product()
    {
        foreach (var product in Products)
        {
            for (var index = 0; index < product.Variants.Length; index++)
            {
                var variant = product.Variants[index];
                if (variant.SharesStockWith is not null)
                {
                    variant.Stock.ShouldBe(0);
                    product.Variants.Take(index).ShouldContain(holder => holder.Sku == variant.SharesStockWith);
                }
            }
        }
    }

    [Fact]
    public void Has_the_four_documented_coupons_and_two_accounts_that_are_not_real()
    {
        DemoCatalogueData.Coupons.Select(coupon => coupon.Code).ShouldBe(["WELCOME10", "CAKES25", "SOLDOUT", "EXPIRED"]);
        DemoCatalogueData.Coupons.Single(coupon => coupon.Code == "EXPIRED").EndsInDays.ShouldBeLessThan(0);
        DemoCatalogueData.BankAccounts.Select(account => account.AccountType).ShouldBe(["Checking", "Savings"]);
        DemoCatalogueData.BankAccounts.ShouldAllBe(account => account.Instructions.Contains("ficticia", StringComparison.Ordinal));
    }

    [Fact]
    public void Carries_the_flavour_only_when_the_variant_has_one()
    {
        DemoCatalogue.Attributes(new("A", "Grande", "1.00", 1)).ShouldBe("""[{"name":"Tama\u00F1o","value":"Grande"}]""");
        DemoCatalogue.Attributes(new("A", "Grande", "1.00", 1, Flavour: "Coco")).ShouldContain("Coco");
    }

    [Fact]
    public void The_demo_accounts_are_the_ones_written_in_the_guide()
    {
        var guide = File.ReadAllText(Repository.File("docs", "operations", "test-accounts.md"));

        DemoAccounts.All.Select(account => account.IdRole).ShouldBe([(byte)3, (byte)2, (byte)1, (byte)1]);
        foreach (var account in DemoAccounts.All)
        {
            account.Email.ShouldEndWith(".test");
            guide.ShouldContain(account.Email);
        }
    }

    [Fact]
    public async Task Hashes_a_password_with_argon2id_and_a_new_salt_each_time()
    {
        var first = await Argon2idPasswordHasher.HashAsync("una-clave-larga");
        var second = await Argon2idPasswordHasher.HashAsync("una-clave-larga");

        first.ShouldStartWith(string.Create(CultureInfo.InvariantCulture, $"$argon2id$v=19$m=19456,t=2,p=1$"));
        first.ShouldNotBe(second);
        (await Argon2idPasswordHasher.VerifyAsync(first, "una-clave-larga")).ShouldBeTrue();
    }

    [GeneratedRegex(@"^[0-9]+\.[0-9]{2}$")]
    private static partial Regex Money();
}
