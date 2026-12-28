using MicroCommerce.ApiService.Infrastructure;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MicroCommerce.UnitTests.Infrastructure;

public class ProblemsTests
{
    [Theory]
    [InlineData(Problems.ProductVersionConflict)]
    [InlineData(Problems.CategoryHasProducts)]
    [InlineData(Problems.CategoryHasChildren)]
    [InlineData(Problems.CategoryNameTaken)]
    [InlineData(Problems.ImageLimitReached)]
    [InlineData(Problems.CartConflict)]
    [InlineData(Problems.CartEmpty)]
    [InlineData(Problems.CartLinesNotBuyable)]
    [InlineData(Problems.OrderOpen)]
    [InlineData(Problems.OrderTotalChanged)]
    [InlineData(Problems.OrderNotPaid)]
    public void Every_conflict_type_is_a_409_with_that_type_and_a_title(string type)
    {
        var problem = Problems.Conflict(type).ShouldBeOfType<ProblemHttpResult>().ProblemDetails;

        problem.Status.ShouldBe(409);
        problem.Type.ShouldBe(type);
        problem.Title.ShouldNotBeNullOrWhiteSpace();
    }
}
