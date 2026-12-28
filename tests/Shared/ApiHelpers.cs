using System.Net.Http.Json;

namespace MicroCommerce.Testing;

public sealed record ProblemDto(int? Status, string? Type, string? Title, Dictionary<string, string[]>? Errors);

public static class ApiHelpers
{
    public static async Task<ProblemDto> ProblemAsync(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDto>(TestContext.Current.CancellationToken))!;
}
