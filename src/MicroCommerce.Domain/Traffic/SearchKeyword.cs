using System.Text;
using MicroCommerce.Domain.SharedKernel;
using Vogen;

namespace MicroCommerce.Domain.Traffic;

/// <summary>
/// What a visitor searched for, in the form it is counted in: "  Cốc   GỐM " and "cốc gốm" are one
/// keyword (FR-003). Diacritics are kept, because they change the meaning of Vietnamese words.
/// </summary>
[ValueObject<string>(throws: typeof(DomainRuleViolation))]
public readonly partial struct SearchKeyword
{
    public const int MaxLength = 200;

    private static string NormalizeInput(string input) =>
        string.Join(' ', (input ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Normalize(NormalizationForm.FormC)
            .ToLowerInvariant();

    private static Validation Validate(string input) =>
        input.Length is >= 1 and <= MaxLength
            ? Validation.Ok
            : Validation.Invalid($"A Search keyword must be 1 to {MaxLength} characters");
}
