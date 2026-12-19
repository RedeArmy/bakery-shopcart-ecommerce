// Vectores de RFC 6238 y nombres de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Text;
using Microsoft.Extensions.Options;
using ShopCart.Identity.Infrastructure;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>El segundo factor sin base de datos: la contraseña de un solo uso, el cifrado del secreto y el desafío firmado.</summary>
public sealed class SecondFactorUnitTests
{
    // El secreto de la tabla de pruebas del apéndice B de RFC 6238 para SHA-1
    private static readonly byte[] Rfc6238Secret = Encoding.ASCII.GetBytes("12345678901234567890");

    private static SecondFactorKeys Keys(string key = TestTokens.MfaKey) =>
        new(Options.Create(new SecondFactorSettings { EncryptionKey = key }));

    // Los códigos de 8 dígitos del RFC, acortados a los 6 últimos: la misma truncación módulo 10^6
    [Theory]
    [InlineData(59L, "287082")]
    [InlineData(1111111109L, "081804")]
    [InlineData(1111111111L, "050471")]
    [InlineData(1234567890L, "005924")]
    [InlineData(2000000000L, "279037")]
    [InlineData(20000000000L, "353130")]
    public void Computes_the_codes_of_the_rfc_test_vectors(long seconds, string expected) =>
        Totp.Compute(Rfc6238Secret, seconds / Totp.StepSeconds).ShouldBe(expected);

    [Fact]
    public void Accepts_the_previous_the_current_and_the_next_step_and_nothing_else()
    {
        const long current = 1_000_000;

        foreach (var offset in new long[] { -1, 0, 1 })
        {
            Totp.Match(Rfc6238Secret, Totp.Compute(Rfc6238Secret, current + offset), current).ShouldBe(current + offset);
        }

        Totp.Match(Rfc6238Secret, Totp.Compute(Rfc6238Secret, current - 2), current).ShouldBeNull();
        Totp.Match(Rfc6238Secret, Totp.Compute(Rfc6238Secret, current + 2), current).ShouldBeNull();
        Totp.Match(Rfc6238Secret, "000000" == Totp.Compute(Rfc6238Secret, current) ? "000001" : "000000", current).ShouldBeNull();
    }

    [Theory]
    [InlineData("123456", true)]
    [InlineData("12345", false)]
    [InlineData("1234567", false)]
    [InlineData("12345a", false)]
    [InlineData("١٢٣٤٥٦", false)]
    public void Only_six_ascii_digits_look_like_a_code(string value, bool expected) => Totp.LooksLikeCode(value).ShouldBe(expected);

    [Fact]
    public void Writes_a_secret_in_base_32_the_way_authenticator_apps_read_it() =>
        Base32.Encode(Rfc6238Secret).ShouldBe("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ");

    [Fact]
    public void The_provisioning_address_carries_the_secret_the_issuer_and_the_parameters_of_the_standard()
    {
        var uri = Totp.ProvisioningUri("Luca's Bakery", "ana@shopcart.test", "ABC234");

        uri.ShouldBe("otpauth://totp/Luca%27s%20Bakery:ana%40shopcart.test?secret=ABC234&issuer=Luca%27s%20Bakery&algorithm=SHA1&digits=6&period=30");
    }

    [Fact]
    public void Encrypts_the_secret_with_a_new_nonce_every_time_and_decrypts_it_back()
    {
        var keys = Keys();

        var first = keys.Encrypt(Rfc6238Secret);
        var second = keys.Encrypt(Rfc6238Secret);

        first.Length.ShouldBe(12 + 16 + Rfc6238Secret.Length);
        first.ShouldNotBe(second);
        keys.Decrypt(first).ShouldBe(Rfc6238Secret);
        first.AsSpan(28).ToArray().ShouldNotBe(Rfc6238Secret);
    }

    [Fact]
    public void A_stored_secret_cannot_be_read_with_another_key_or_after_a_change()
    {
        var stored = Keys().Encrypt(Rfc6238Secret);
        var changed = (byte[])stored.Clone();
        changed[^1] ^= 0x01;

        Should.Throw<System.Security.Cryptography.CryptographicException>(() => Keys("another-key-of-more-than-twenty-four-characters").Decrypt(stored));
        Should.Throw<System.Security.Cryptography.CryptographicException>(() => Keys().Decrypt(changed));
    }

    [Fact]
    public void A_challenge_names_its_account_and_only_lasts_five_minutes()
    {
        var keys = Keys();
        var now = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);

        var challenge = keys.IssueChallenge(42, now);

        keys.ReadChallenge(challenge, now).ShouldBe(42);
        keys.ReadChallenge(challenge, now.AddMinutes(4).AddSeconds(59)).ShouldBe(42);
        keys.ReadChallenge(challenge, now.AddMinutes(5)).ShouldBeNull();
    }

    [Fact]
    public void A_challenge_that_was_changed_or_signed_with_another_key_is_refused()
    {
        var keys = Keys();
        var now = DateTime.UtcNow;
        var challenge = keys.IssueChallenge(42, now);
        var parts = challenge.Split('.');
        var forgedPayload = Convert.ToBase64String(Encoding.ASCII.GetBytes($"43.{new DateTimeOffset(now.AddHours(1)).ToUnixTimeSeconds()}")).TrimEnd('=');

        keys.ReadChallenge($"{forgedPayload}.{parts[1]}", now).ShouldBeNull();
        keys.ReadChallenge(challenge[..^2] + (challenge[^2] == 'A' ? 'B' : 'A') + challenge[^1], now).ShouldBeNull();
        Keys("another-key-of-more-than-twenty-four-characters").ReadChallenge(challenge, now).ShouldBeNull();
        keys.ReadChallenge(string.Empty, now).ShouldBeNull();
        keys.ReadChallenge("abc", now).ShouldBeNull();
        keys.ReadChallenge("a.b.c", now).ShouldBeNull();
        keys.ReadChallenge("!!!.???", now).ShouldBeNull();
    }

    [Fact]
    public void The_digest_of_a_recovery_code_does_not_depend_on_the_key_of_the_secret_or_the_challenge()
    {
        var keys = Keys();

        keys.HashRecoveryCode("ABCDE23456").ShouldBe(keys.HashRecoveryCode("ABCDE23456"));
        keys.HashRecoveryCode("ABCDE23456").ShouldNotBe(keys.HashRecoveryCode("ABCDE23457"));
        keys.HashRecoveryCode("ABCDE23456").ShouldNotBe(Keys("another-key-of-more-than-twenty-four-characters").HashRecoveryCode("ABCDE23456"));
        keys.HashRecoveryCode("ABCDE23456").Length.ShouldBe(64);
    }

    [Fact]
    public void Recovery_codes_are_ten_different_ones_written_in_two_groups_without_confusing_characters()
    {
        var codes = SecondFactorStore.NewRecoveryCodes(10);

        codes.Count.ShouldBe(10);
        codes.Distinct().Count().ShouldBe(10);
        codes.ShouldAllBe(code => System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-HJ-NP-Z2-9]{5}-[A-HJ-NP-Z2-9]{5}$"));
    }

    [Theory]
    [InlineData("abcde-23456", "ABCDE23456")]
    [InlineData("  ABCDE 23456 ", "ABCDE23456")]
    [InlineData("123 456", "123456")]
    public void A_code_typed_by_a_person_is_compared_without_case_spaces_or_hyphens(string typed, string expected) =>
        SecondFactorStore.Normalise(typed).ShouldBe(expected);

    [Theory]
    [InlineData("ABCDE23456", true)]
    [InlineData("ABCDE2345", false)]
    [InlineData("ABCDE2345O", false)]
    [InlineData("ABCDE2345I", false)]
    public void Only_ten_characters_of_the_alphabet_look_like_a_recovery_code(string value, bool expected) =>
        SecondFactorStore.LooksLikeRecoveryCode(value).ShouldBe(expected);
}
