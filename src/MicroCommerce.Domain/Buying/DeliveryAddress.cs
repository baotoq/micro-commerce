using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.Domain.Buying;

/// <summary>Where a Checkout's Orders are delivered. Personal data: never logged (008 FR-015).</summary>
public sealed record DeliveryAddress
{
    public const int MaxRecipientNameLength = 100;
    public const int MaxPhoneLength = 20;
    public const int MinPhoneDigits = 8;
    public const int MaxStreetLength = 200;
    public const int MaxWardLength = 100;

    public DeliveryAddress(string recipientName, string phone, string street, string ward, string province)
    {
        RecipientName = Required(recipientName, MaxRecipientNameLength, "recipient name");
        Phone = IsPhone(phone) ? phone.Trim() : throw new DomainRuleViolation("A Delivery Address needs a valid phone number");
        Street = Required(street, MaxStreetLength, "street");
        Ward = Required(ward, MaxWardLength, "ward");
        Province = Provinces.Contains(province) ? province : throw new DomainRuleViolation("A Delivery Address needs a known province");
    }

    public string RecipientName { get; }

    public string Phone { get; }

    public string Street { get; }

    public string Ward { get; }

    public string Province { get; }

    /// <summary>
    /// The 34 provinces and centrally run cities since the 2025 reorganisation, which also dropped districts:
    /// https://en.baochinhphu.vn/names-and-administrative-centers-of-34-provinces-and-centrally-run-cities-specified-111250415094350491.htm
    /// </summary>
    public static readonly IReadOnlyList<string> Provinces =
    [
        "An Giang", "Bắc Ninh", "Cà Mau", "Cao Bằng", "Cần Thơ", "Đà Nẵng", "Đắk Lắk", "Điện Biên",
        "Đồng Nai", "Đồng Tháp", "Gia Lai", "Hà Nội", "Hà Tĩnh", "Hải Phòng", "Hồ Chí Minh", "Huế",
        "Hưng Yên", "Khánh Hòa", "Lai Châu", "Lạng Sơn", "Lào Cai", "Lâm Đồng", "Nghệ An", "Ninh Bình",
        "Phú Thọ", "Quảng Ngãi", "Quảng Ninh", "Quảng Trị", "Sơn La", "Tây Ninh", "Thái Nguyên",
        "Thanh Hóa", "Tuyên Quang", "Vĩnh Long",
    ];

    /// <summary>Digits with an optional leading +, and spaces, dots, dashes or brackets between them.</summary>
    public static bool IsPhone(string? value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        return trimmed.Length <= MaxPhoneLength
            && trimmed.Count(char.IsAsciiDigit) >= MinPhoneDigits
            && trimmed.Select((c, i) => char.IsAsciiDigit(c) || " .-()".Contains(c) || (c == '+' && i == 0)).All(ok => ok);
    }

    private static string Required(string value, int maxLength, string part)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > maxLength)
            throw new DomainRuleViolation($"A Delivery Address {part} must be 1 to {maxLength} characters");
        return trimmed;
    }
}
