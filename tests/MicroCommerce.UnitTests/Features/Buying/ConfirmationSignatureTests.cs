using MicroCommerce.ApiService.Features.Buying.Payments;

namespace MicroCommerce.UnitTests.Features.Buying;

public class ConfirmationSignatureTests
{
    private const string Body = """{"attemptId":"x"}""";

    [Fact]
    public void Accepts_its_own_signature_in_either_case()
    {
        var signature = ConfirmationSignature.Sign(Body, "key");

        ConfirmationSignature.IsValid(Body, signature, "key").ShouldBeTrue();
        ConfirmationSignature.IsValid(Body, signature.ToLowerInvariant(), "key").ShouldBeTrue();
    }

    [Fact]
    public void Refuses_another_key_a_changed_body_and_no_signature()
    {
        var signature = ConfirmationSignature.Sign(Body, "key");

        ConfirmationSignature.IsValid(Body, signature, "other").ShouldBeFalse();
        ConfirmationSignature.IsValid(Body + " ", signature, "key").ShouldBeFalse();
        ConfirmationSignature.IsValid(Body, null, "key").ShouldBeFalse();
        ConfirmationSignature.IsValid(Body, "", "key").ShouldBeFalse();
    }
}
