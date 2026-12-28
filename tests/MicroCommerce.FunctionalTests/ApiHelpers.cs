using System.Net.Http.Json;

namespace MicroCommerce.FunctionalTests;

public sealed record ProblemDto(int? Status, string? Type, string? Title, Dictionary<string, string[]>? Errors);

public sealed record PageDto<T>(List<T> Items, int Page, int PageSize, int TotalCount);

public static class ApiHelpers
{
    /// <summary>A client signed in as an Admin nobody else is.</summary>
    public static HttpClient NewAdmin(this ApiFixture app) => app.ClientFor(TestActor.Admin());

    public static async Task<ProblemDto> ProblemAsync(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDto>(TestContext.Current.CancellationToken))!;
}
