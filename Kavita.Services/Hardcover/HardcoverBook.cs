using System.Collections.Generic;

namespace Kavita.Services.Hardcover;

/// <param name="Id"></param>
/// <param name="Slug">Its page on Hardcover</param>
/// <param name="Title"></param>
/// <param name="Readers"></param>
/// <param name="Rating">Null when hardly anyone rated it</param>
/// <param name="Genres"></param>
public sealed record HardcoverBook(int Id, string Slug, string Title, int Readers, float? Rating, List<HardcoverGenre> Genres);

/// <param name="Name">As on Hardcover, where the same genre has many spellings</param>
/// <param name="Votes">How many readers picked it</param>
public sealed record HardcoverGenre(string Name, int Votes);
