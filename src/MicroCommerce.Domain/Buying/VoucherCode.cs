using MicroCommerce.Domain.SharedKernel;
using Vogen;

namespace MicroCommerce.Domain.Buying;

/// <summary>
/// What a Buyer types to use a Voucher: 4 to 20 letters (A to Z) and digits. Letter case doesn't matter, so it
/// is kept in upper case. Unique within its Merchant (022 FR-002).
/// </summary>
[ValueObject<string>(throws: typeof(DomainRuleViolation))]
public readonly partial struct VoucherCode
{
    public const int MinLength = 4;
    public const int MaxLength = 20;

    private static string NormalizeInput(string input) => input?.Trim().ToUpperInvariant() ?? string.Empty;

    private static Validation Validate(string input) =>
        input.Length is >= MinLength and <= MaxLength && input.All(char.IsAsciiLetterOrDigit)
            ? Validation.Ok
            : Validation.Invalid($"A Voucher's code must be {MinLength} to {MaxLength} letters (A to Z) and digits");
}
