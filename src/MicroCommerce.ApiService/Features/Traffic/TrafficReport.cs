using System.Data.Common;
using System.Globalization;
using ClickHouse.Driver;
using ClickHouse.Driver.ADO.Parameters;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using MicroCommerce.Domain.Traffic;

namespace MicroCommerce.ApiService.Features.Traffic;

public sealed record KeywordTraffic(string Keyword, long Searches, long Views);

public sealed record TrafficFigures(
    IReadOnlyDictionary<DateOnly, long> ViewsByDay,
    IReadOnlyList<(ProductId ProductId, long Views)> TopProducts,
    IReadOnlyList<KeywordTraffic> TopKeywords);

/// <summary>The figures can't be read now: ClickHouse isn't configured, is unreachable or has no copy of the tables yet.</summary>
public sealed class TrafficUnavailableException(Exception? inner = null) : Exception("The Traffic Overview's figures can't be read.", inner);

/// <summary>
/// Reads one Merchant's figures from ClickHouse's copy of the Traffic tables. The
/// MaterializedPostgreSQL engine applies FINAL itself, so a row delivered twice counts once.
/// An environment without ClickHouse has no client.
/// </summary>
public sealed class TrafficReport(IClickHouseClient? clickHouse = null)
{
    public const int Top = 10;

    /// <summary>A keyword searched less often could be something personal one visitor typed (FR-008).</summary>
    public const int MinSearches = 3;

    private const string ViewsByDay = $$"""
        SELECT toString(toDate(viewed_at, 'Asia/Ho_Chi_Minh')) AS day, toInt64(count()) AS views
        FROM {{TrafficReplication.Database}}.product_views
        WHERE merchant_id = {merchant:UUID}
          AND viewed_at >= fromUnixTimestamp64Milli({from:Int64}) AND viewed_at < fromUnixTimestamp64Milli({to:Int64})
        GROUP BY day
        """;

    private static readonly string TopProducts = $$"""
        SELECT product_id, toInt64(count()) AS views
        FROM {{TrafficReplication.Database}}.product_views
        WHERE merchant_id = {merchant:UUID}
          AND viewed_at >= fromUnixTimestamp64Milli({from:Int64}) AND viewed_at < fromUnixTimestamp64Milli({to:Int64})
        GROUP BY product_id
        ORDER BY views DESC, product_id
        LIMIT {{Top}}
        """;

    private static readonly string TopKeywords = $$"""
        SELECT s.keyword, s.searches, toInt64(v.views) AS views
        FROM (
            SELECT keyword, toInt64(count()) AS searches
            FROM {{TrafficReplication.Database}}.product_searches
            WHERE searched_at >= fromUnixTimestamp64Milli({from:Int64}) AND searched_at < fromUnixTimestamp64Milli({to:Int64})
            GROUP BY keyword
            HAVING searches >= {{MinSearches}}
            ORDER BY searches DESC, keyword
            LIMIT {{Top}}
        ) AS s
        LEFT JOIN (
            SELECT assumeNotNull(search_keyword) AS keyword, count() AS views
            FROM {{TrafficReplication.Database}}.product_views
            WHERE merchant_id = {merchant:UUID} AND search_keyword IS NOT NULL
              AND viewed_at >= fromUnixTimestamp64Milli({from:Int64}) AND viewed_at < fromUnixTimestamp64Milli({to:Int64})
            GROUP BY keyword
        ) AS v ON v.keyword = s.keyword
        ORDER BY s.searches DESC, s.keyword
        """;

    /// <summary>Views by day cover the period and the one before it; the rest covers the period only.</summary>
    public async Task<TrafficFigures> ReadAsync(MerchantId merchantId, TrafficPeriod period, CancellationToken ct)
    {
        if (clickHouse is null) throw new TrafficUnavailableException();

        try
        {
            var viewsByDay = QueryAsync(ViewsByDay, merchantId, period.Previous.Start, period.End,
                r => (Day: DateOnly.ParseExact(r.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture), Views: r.GetInt64(1)), ct);
            var topProducts = QueryAsync(TopProducts, merchantId, period.Start, period.End,
                r => (ProductId.From(r.GetGuid(0)), r.GetInt64(1)), ct);
            var topKeywords = QueryAsync(TopKeywords, merchantId, period.Start, period.End,
                r => new KeywordTraffic(r.GetString(0), r.GetInt64(1), r.GetInt64(2)), ct);
            await Task.WhenAll(viewsByDay, topProducts, topKeywords);

            return new TrafficFigures((await viewsByDay).ToDictionary(d => d.Day, d => d.Views), await topProducts, await topKeywords);
        }
        // An OperationCanceledException without the request being aborted is the client's own timeout.
        catch (Exception e) when (e is DbException or HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new TrafficUnavailableException(e);
        }
    }

    private async Task<List<T>> QueryAsync<T>(
        string sql, MerchantId merchantId, DateTimeOffset from, DateTimeOffset to, Func<DbDataReader, T> read, CancellationToken ct)
    {
        var parameters = new ClickHouseParameterCollection
        {
            new ClickHouseDbParameter { ParameterName = "merchant", Value = merchantId.Value },
            new ClickHouseDbParameter { ParameterName = "from", Value = from.ToUnixTimeMilliseconds() },
            new ClickHouseDbParameter { ParameterName = "to", Value = to.ToUnixTimeMilliseconds() },
        };
        await using var reader = await clickHouse!.ExecuteReaderAsync(sql, parameters, cancellationToken: ct);
        var rows = new List<T>();
        while (await reader.ReadAsync(ct)) rows.Add(read(reader));
        return rows;
    }
}
