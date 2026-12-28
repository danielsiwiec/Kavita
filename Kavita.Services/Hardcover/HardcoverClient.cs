using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Flurl.Http;
using Kavita.Common;

namespace Kavita.Services.Hardcover;

public sealed class HardcoverClient
{
    private const string ApiUrl = "https://api.hardcover.app/v1/graphql";

    /// <summary>
    /// Hardcover allows 60 requests a minute
    /// </summary>
    internal TimeSpan MinInterval { get; init; } = TimeSpan.FromSeconds(1.1);
    private DateTime _lastRequestUtc;

    /// <returns>The data of the answer</returns>
    /// <exception cref="FlurlHttpException">Hardcover could not be read, or did not accept the key</exception>
    /// <exception cref="KavitaException">Hardcover answered with something other than data</exception>
    public async Task<JsonElement> Query(string apiKey, string query, object? variables = null, CancellationToken ct = default)
    {
        var wait = _lastRequestUtc + MinInterval - DateTime.UtcNow;
        if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
        _lastRequestUtc = DateTime.UtcNow;

        var response = await ApiUrl
            .WithOAuthBearerToken(apiKey)
            .WithHeader("User-Agent", "Kavita")
            .WithTimeout(TimeSpan.FromSeconds(30))
            .PostJsonAsync(new { query, variables = variables ?? new { } }, cancellationToken: ct)
            .ReceiveJson<JsonElement>();

        if (response.ValueKind == JsonValueKind.Object
            && !response.TryGetProperty("errors", out _)
            && response.TryGetProperty("data", out var data)
            && data.ValueKind == JsonValueKind.Object)
        {
            return data;
        }

        throw new KavitaException("Hardcover did not answer the query");
    }

    /// <summary>
    /// Whether <see cref="Query"/> gave up, which is no reason to stop everything else
    /// </summary>
    public static bool IsFailure(Exception ex) => ex is FlurlHttpException or KavitaException;

    /// <summary>
    /// The key works, but may not do this
    /// </summary>
    public static async Task<bool> IsMissingPermission(Exception ex)
    {
        // A blocked request has the same status, but not this error
        return ex is FlurlHttpException { StatusCode: 403 } http && (await http.GetResponseStringAsync()).Contains("insufficient_scope");
    }
}
