using Microsoft.EntityFrameworkCore;
using NorthPole.Core.Content;
using NorthPole.Core.Editions;
using NorthPole.Data.Entities;

namespace NorthPole.Data.Services;

/// <summary>
/// Copies built-in starter content into the database, each item once. A "seeded:&lt;game&gt;" setting (or
/// "seeded:&lt;edition&gt;:&lt;game&gt;" for edition packs) marks the pack, and "seeded-items:…" lists the
/// item ids offered, so items added in later versions arrive while content an admin deleted never
/// comes back unasked (see <see cref="SeedOffer"/>).
/// </summary>
public static class DatabaseSeeder
{
    private const string EditionsUpgradeKey = "seed-editions:1";

    private static string SeededKey(SeedContent.SeedPack p) =>
        p.Pack == EditionCatalog.Christmas ? $"seeded:{p.GameType}" : $"seeded:{p.Pack}:{p.GameType}";

    private static string ItemsKey(SeedContent.SeedPack p) => "seeded-items:" + SeededKey(p)["seeded:".Length..];

    private static ContentEntry Entry(ContentItem i) => new()
    {
        Id = i.Id,
        GameType = i.GameType,
        Prompt = i.Prompt,
        Answer = i.Answer,
        Alternates = i.Alternates.ToList(),
        Note = i.Note,
        Tags = i.Tags.ToList(),
        Editions = i.Editions.ToList(),
        Source = "seed",
    };

    public static async Task<int> SeedContentAsync(AppDbContext db, CancellationToken ct = default)
    {
        await UpgradeEditionsAsync(db, ct);
        var added = 0;
        foreach (var pack in SeedContent.Packs)
        {
            var key = SeededKey(pack);
            var itemsKey = ItemsKey(pack);
            var packSeeded = await db.Settings.AnyAsync(s => s.Key == key, ct);
            var itemsRow = await db.Settings.FirstOrDefaultAsync(s => s.Key == itemsKey, ct);
            var offered = itemsRow is null ? null : ParseIds(itemsRow.Value);
            var ids = pack.Items.Select(i => i.Id).ToList();
            var existing = await db.Content.Where(c => ids.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct);
            foreach (var i in SeedOffer.ToAdd(pack, offered, packSeeded, existing))
            {
                db.Content.Add(Entry(i));
                added++;
            }
            var all = (offered ?? []).Union(ids).Order().ToList();
            var value = System.Text.Json.JsonSerializer.Serialize(all);
            if (itemsRow is null) db.Settings.Add(new AppSetting { Key = itemsKey, Value = value });
            else if (itemsRow.Value != value) { itemsRow.Value = value; itemsRow.UpdatedAt = DateTimeOffset.UtcNow; }
            if (!packSeeded) db.Settings.Add(new AppSetting { Key = key, Value = DateTimeOffset.UtcNow.ToString("O") });
        }
        await db.SaveChangesAsync(ct);
        return added;
    }

    /// <summary>
    /// Once, after editions arrived: built-in Christmas items that suit every edition get their editions
    /// widened (the migration marked all existing content Christmas-only). Rows an admin changed are left alone.
    /// </summary>
    private static async Task UpgradeEditionsAsync(AppDbContext db, CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == EditionsUpgradeKey, ct)) return;
        var wider = SeedContent.Packs.Where(p => p.Pack == EditionCatalog.Christmas)
            .SelectMany(p => p.Items)
            .Where(i => !(i.Editions.Count == 1 && i.Editions[0] == EditionCatalog.Christmas))
            .ToDictionary(i => i.Id);
        var ids = wider.Keys.ToList();
        var rows = await db.Content.Where(c => ids.Contains(c.Id) && c.Source == "seed").ToListAsync(ct);
        foreach (var row in rows.Where(r => r.Editions.Count == 1 && r.Editions[0] == EditionCatalog.Christmas && r.Prompt == wider[r.Id].Prompt))
        {
            row.Editions = wider[row.Id].Editions.ToList();
            row.UpdatedAt = DateTimeOffset.UtcNow;
        }
        db.Settings.Add(new AppSetting { Key = EditionsUpgradeKey, Value = DateTimeOffset.UtcNow.ToString("O") });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The recorded ids, or null if the record can't be read (then the cautious legacy rule applies).</summary>
    private static List<Guid>? ParseIds(string json)
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<List<Guid>>(json); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>Re-adds any missing built-in items for a game, from every pack (admin "restore starter content").</summary>
    public static async Task<int> RestoreSeedAsync(AppDbContext db, string gameType, CancellationToken ct = default)
    {
        var seed = SeedContent.For(gameType);
        var existing = await db.Content.Where(c => c.GameType == gameType).Select(c => c.Id).ToListAsync(ct);
        var added = 0;
        foreach (var i in seed.Where(i => !existing.Contains(i.Id)))
        {
            db.Content.Add(Entry(i));
            added++;
        }
        await db.SaveChangesAsync(ct);
        return added;
    }
}
