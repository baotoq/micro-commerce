using MicroCommerce.Domain.SharedKernel;
using MicroCommerce.Domain.Traffic;

namespace MicroCommerce.UnitTests.Domain.Traffic;

public class SearchKeywordTests
{
    [Theory]
    [InlineData("  Cốc   GỐM ")]
    [InlineData("cốc\tgốm")]
    [InlineData("Co\u0302\u0301c go\u0302\u0301m")] // the same letters, typed as base letter plus marks
    public void Spelling_variants_are_one_keyword(string typed) =>
        SearchKeyword.From(typed).ShouldBe(SearchKeyword.From("cốc gốm"));

    [Fact]
    public void Diacritics_are_kept() => SearchKeyword.From("cốc").ShouldNotBe(SearchKeyword.From("coc"));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_search_is_not_a_keyword(string typed) =>
        Should.Throw<DomainRuleViolation>(() => SearchKeyword.From(typed));

    [Fact]
    public void A_keyword_is_at_most_200_characters()
    {
        SearchKeyword.TryFrom(new string('a', 200), out _).ShouldBeTrue();
        SearchKeyword.TryFrom(new string('a', 201), out _).ShouldBeFalse();
    }
}
