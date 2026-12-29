using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Flurl;
using Flurl.Http;
using Kavita.Common;

namespace Kavita.Services.Goodreads;

/// <summary>
/// Reads public pages of Goodreads, which has no API. Says that it is Kavita, takes its time, and gives up when Goodreads asks for a browser
/// </summary>
public sealed class GoodreadsClient
{
    private const string BaseUrl = "https://www.goodreads.com/";

    internal TimeSpan MinInterval { get; init; } = TimeSpan.FromSeconds(1.5);
    internal TimeSpan PauseAfterFailure { get; init; } = TimeSpan.FromSeconds(30);
    private DateTime _lastRequestUtc;

    /// <exception cref="FlurlHttpException">Goodreads could not be read</exception>
    /// <exception cref="GoodreadsBotCheckException">Goodreads only shows the page to a browser</exception>
    public async Task<string> Get(string path, object? query = null, CancellationToken ct = default)
    {
        var wait = _lastRequestUtc + MinInterval - DateTime.UtcNow;
        if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
        _lastRequestUtc = DateTime.UtcNow;

        var response = await BaseUrl
            .AppendPathSegment(path)
            .SetQueryParams(query)
            .WithHeader("User-Agent", "Kavita")
            .WithTimeout(TimeSpan.FromSeconds(30))
            .GetAsync(cancellationToken: ct);
        // The bot check, which has an empty page
        if (response.StatusCode == (int) HttpStatusCode.Accepted) throw new GoodreadsBotCheckException();

        return await response.GetStringAsync();
    }

    /// <summary>
    /// Makes the next request wait longer. Goodreads answers with 503 when it has had enough for a moment
    /// </summary>
    public void Pause() => _lastRequestUtc = DateTime.UtcNow + PauseAfterFailure;

    /// <summary>
    /// Whether <see cref="Get"/> gave up, or the page was not the expected one, which is no reason to stop everything else
    /// </summary>
    public static bool IsFailure(Exception ex) => ex is FlurlHttpException or KavitaException;
}

/// <summary>
/// Nothing to get around, only to wait for
/// </summary>
public sealed class GoodreadsBotCheckException() : KavitaException("Goodreads asked for a browser");
