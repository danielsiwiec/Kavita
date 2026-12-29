using System.Collections.Generic;

namespace Kavita.Services.BookSync;

/// <summary>
/// A library book as Hardcover or Goodreads knows it
/// </summary>
/// <param name="Id"></param>
/// <param name="Slug">The last part of the address of its page</param>
/// <param name="Title"></param>
/// <param name="Readers"></param>
/// <param name="Rating">Null when hardly anyone rated it</param>
/// <param name="Genres"></param>
public sealed record FoundBook(int Id, string Slug, string Title, int Readers, float? Rating, List<FoundGenre> Genres)
{
    /// <summary>
    /// Of this edition. Hardcover is not asked for it
    /// </summary>
    public string? Isbn { get; init; }
    /// <summary>
    /// Only what the search knows about the book, so without genres and ISBN
    /// </summary>
    public bool IsPartial { get; init; }
}

/// <param name="Name">As readers write it, so the same genre can have many spellings</param>
/// <param name="Votes">How many readers picked it</param>
public sealed record FoundGenre(string Name, int Votes);
