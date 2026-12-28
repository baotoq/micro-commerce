using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MicroCommerce.AppHost;

/// <summary>
/// The model that turns text into embeddings, for search by meaning. Docker Model Runner loads it for the first question and
/// drops it after five quiet minutes, so an idle shop doesn't pay for it.
/// </summary>
internal static class EmbeddingModel
{
    /// <summary>Google's EmbeddingGemma, which knows over 100 languages, in the smallest form there is.</summary>
    private const string Model = "ai/embeddinggemma:q4_0";

    /// <summary>Catalog doesn't wait for the model. Until it is there, search only looks at words.</summary>
    public static void WithEmbeddings<T>(this IResourceBuilder<T> catalog, bool ephemeral) where T : IResourceWithEnvironment
    {
        var runner = catalog.ApplicationBuilder.AddContainer("embeddings", "docker/model-runner", "v1.2.11")
            .WithHttpEndpoint(targetPort: 12434, name: "http")
            .WithHttpHealthCheck("/engines/status")
            // One text at a time, up to the 2048 tokens that the model can read. The default takes no more than 512.
            .WithEnvironment("LLAMA_ARG_CTX_SIZE", "2048")
            .WithEnvironment("LLAMA_ARG_UBATCH", "2048")
            .WithEnvironment("LLAMA_ARG_N_PARALLEL", "1")
            // With a thread for every core, they wait for each other as soon as the machine does something else: a search then took
            // 3 seconds in place of 50 ms.
            .WithEnvironment("LLAMA_ARG_THREADS", "2")
            // Otherwise it keeps a second copy of the model in memory, for answers that are a few milliseconds faster.
            .WithEnvironment("LLAMA_ARG_REPACK", "0")
            .OnResourceReady(DownloadAsync);
        if (!ephemeral) runner.WithVolume("embedding-models", "/models").WithLifetime(ContainerLifetime.Persistent);

        catalog
            .WithEnvironment("EMBEDDINGS_URL", ReferenceExpression.Create($"{runner.GetEndpoint("http")}/engines/v1"))
            .WithEnvironment("EMBEDDINGS_MODEL", Model);
    }

    /// <summary>Does nothing when the volume already has the model.</summary>
    private static async Task DownloadAsync(ContainerResource runner, ResourceReadyEvent ready, CancellationToken ct)
    {
        var log = ready.Services.GetRequiredService<ResourceLoggerService>().GetLogger(runner);
        log.LogInformation("Downloading {Model}, unless it is already there", Model);
        try
        {
            using var http = new HttpClient { BaseAddress = new(runner.GetEndpoint("http").Url), Timeout = TimeSpan.FromMinutes(30) };
            using var response = await http.PostAsJsonAsync("/models/create", new { from = Model }, ct);
            // It reports its progress line by line, and a failure in the same way.
            var progress = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode && progress.Contains("pulled successfully", StringComparison.Ordinal))
                log.LogInformation("{Model} is ready", Model);
            else
                log.LogError("{Model} can't be downloaded, so search only looks at words: {Answer}", Model, progress.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault());
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            log.LogError(error, "{Model} can't be downloaded, so search only looks at words", Model);
        }
    }
}
