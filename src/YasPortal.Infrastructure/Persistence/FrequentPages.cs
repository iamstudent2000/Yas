using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using YasPortal.Domain.Auditing;

namespace YasPortal.Infrastructure.Persistence;

/// <summary>
/// Finds the pages a person opens most. The page-view events in the audit log (written for every page a person is really shown)
/// are counted per page address. Nothing here changes data.
/// </summary>
public static class FrequentPages
{
    /// <summary>A page address and how many times it was opened.</summary>
    public sealed record PageCount(string Path, int Views);

    // How many of the latest page-view rows are read for one person (enough for a few months of normal use).
    private const int MaxRows = 5000;

    /// <summary>
    /// Counts the pages in page-view rows (each row is the JSON text saved with the event, holding the page address).
    /// Addresses are compared without upper/lower case and without a closing slash; the most opened page comes first.
    /// </summary>
    public static IReadOnlyList<PageCount> Rank(IEnumerable<string?> afterJsonRows)
    {
        var counts = new Dictionary<string, int>();
        foreach (var json in afterJsonRows)
        {
            var path = PathOf(json);
            if (path is null)
                continue;

            counts[path] = counts.GetValueOrDefault(path) + 1;
        }

        return counts.Select(x => new PageCount(x.Key, x.Value)).OrderByDescending(x => x.Views).ThenBy(x => x.Path, StringComparer.Ordinal).ToList();
    }

    // The page address inside one saved event, or null when the text is not what a page view writes.
    private static string? PathOf(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var document = JsonDocument.Parse(json);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("path", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String)
                {
                    var path = property.Value.GetString()!.Trim().TrimEnd('/').ToLowerInvariant();
                    return path.Length == 0 ? "/" : path;
                }
            }
        }
        catch (JsonException)
        {
            // Not a page-view row: ignored.
        }

        return null;
    }

    /// <summary>The pages this person opened since the given time, the most opened first (latest rows only, see MaxRows).</summary>
    public static async Task<IReadOnlyList<PageCount>> ForEmployeeAsync(ApplicationDbContext db, Guid employeeId, DateTime sinceUtc, CancellationToken ct = default)
    {
        var rows = await db.AuditEntries.AsNoTracking()
            .Where(x => x.EmployeeId == employeeId && x.Action == AuditActions.PageViewed && x.OccurredAtUtc >= sinceUtc)
            .OrderByDescending(x => x.OccurredAtUtc)
            .Take(MaxRows)
            .Select(x => x.AfterJson)
            .ToListAsync(ct);
        return Rank(rows);
    }
}
