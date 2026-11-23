using FlowDesk.Core.Icons;

namespace FlowDesk.Core.Tests;

public sealed class AppIconCacheTests : IDisposable
{
    // Valid 1x1 transparent PNG fixture.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private readonly List<string> created = [];

    private string NewDirectory()
    {
        var baseDirectory = Environment.GetEnvironmentVariable("FLOWDESK_TASK037_TEMP");
        if (string.IsNullOrWhiteSpace(baseDirectory))
            baseDirectory = Path.Combine(Path.GetTempPath(), "flowdesk-icons-task037");
        var directory = Path.Combine(baseDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        created.Add(directory);
        return directory;
    }

    private static byte[] PngWith(byte tag) => [.. Png, tag];

    public void Dispose()
    {
        foreach (var directory in created)
        {
            try
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void Memory_hit_extracts_only_once()
    {
        var cache = new AppIconCache(directory: null, capacity: 2);
        var identity = new AppIconIdentity(@"C:\apps\demo.exe", "1:100");
        int extractions = 0;

        var first = cache.Get(identity, () => { extractions++; return Png; });
        var second = cache.Get(identity, () => { extractions++; return PngWith(0x42); });

        Assert.Equal(1, extractions);
        Assert.Same(first, second);
    }

    [Fact]
    public void Disk_cache_is_reused_by_a_new_instance()
    {
        var directory = NewDirectory();
        var identity = new AppIconIdentity(@"C:\apps\demo.exe", "1:100");

        var first = new AppIconCache(directory).Get(identity, () => Png);
        int extractions = 0;
        var second = new AppIconCache(directory).Get(identity, () => { extractions++; return PngWith(0x55); });

        Assert.Equal(0, extractions);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Version_change_extracts_fresh_artwork()
    {
        var directory = NewDirectory();
        const string location = @"C:\apps\demo.exe";
        var cache = new AppIconCache(directory);
        int extractions = 0;

        var first = cache.Get(new AppIconIdentity(location, "1:100"),
            () => { extractions++; return PngWith(1); });
        var second = cache.Get(new AppIconIdentity(location, "2:200"),
            () => { extractions++; return PngWith(2); });

        Assert.Equal(2, extractions);
        Assert.Equal(PngWith(1), first);
        Assert.Equal(PngWith(2), second);
        Assert.NotEqual(first, second);

        var freshInstance = new AppIconCache(directory).Get(new AppIconIdentity(location, "2:200"),
            () => throw new InvalidOperationException("fresh version must come from disk"));
        Assert.Equal(PngWith(2), freshInstance);
    }

    [Fact]
    public void Failed_extraction_is_not_cached()
    {
        var directory = NewDirectory();
        var identity = new AppIconIdentity(@"C:\apps\missing.exe", "1:100");
        var cache = new AppIconCache(directory);
        int extractions = 0;

        Assert.Null(cache.Get(identity, () => { extractions++; return null; }));
        Assert.Null(cache.Get(identity, () => { extractions++; return null; }));
        Assert.Equal(2, extractions);
        Assert.Empty(Directory.GetFiles(directory, "*.png"));

        int later = 0;
        Assert.Null(new AppIconCache(directory).Get(identity, () => { later++; return null; }));
        Assert.Equal(1, later);
    }

    [Fact]
    public void Corrupt_disk_entry_is_replaced_with_a_fresh_extraction()
    {
        var directory = NewDirectory();
        var identity = new AppIconIdentity(@"C:\apps\demo.exe", "1:100");
        Assert.NotNull(new AppIconCache(directory).Get(identity, () => PngWith(1)));
        var cached = Assert.Single(Directory.GetFiles(directory, "*.png"));
        File.WriteAllBytes(cached, [0x89, 0x50, 0x4E, 0x47, 0x00, 0x00, 0x00, 0x00, 0x00]);
        int extractions = 0;

        var result = new AppIconCache(directory).Get(identity, () => { extractions++; return PngWith(2); });

        Assert.Equal(1, extractions);
        Assert.Equal(PngWith(2), result);
        Assert.Equal(PngWith(2), File.ReadAllBytes(cached));
    }

    [Fact]
    public void Validator_rejecting_disk_entry_forces_a_fresh_extraction()
    {
        var directory = NewDirectory();
        var identity = new AppIconIdentity(@"C:\apps\demo.exe", "1:100");
        var stale = PngWith(0x11); // Header-valid PNG, but the validator rejects its content.
        Assert.NotNull(new AppIconCache(directory).Get(identity, () => stale));
        var cached = Assert.Single(Directory.GetFiles(directory, "*.png"));
        Assert.Equal(stale, File.ReadAllBytes(cached));

        var fresh = PngWith(0x22);
        int extractions = 0;
        int validations = 0;
        byte[]? rejected = null;
        var cache = new AppIconCache(directory, validate: bytes =>
        {
            validations++;
            rejected = bytes;
            return bytes.AsSpan().SequenceEqual(fresh);
        });

        var result = cache.Get(identity, () => { extractions++; return fresh; });

        Assert.Equal(1, extractions);
        Assert.Equal(1, validations);
        Assert.Equal(stale, rejected);
        Assert.Equal(fresh, result);
        Assert.Equal(fresh, File.ReadAllBytes(cached));

        var memoryHit = cache.Get(identity, () => throw new InvalidOperationException("memory hit expected"));
        Assert.Equal(fresh, memoryHit);
        Assert.Equal(1, validations);
    }

    [Fact]
    public void Memory_and_disk_are_bounded_by_capacity()
    {
        var identities = Enumerable.Range(0, 3)
            .Select(i => new AppIconIdentity($@"C:\apps\app{i}.exe", "1:100")).ToArray();
        int extractions = 0;
        var memoryOnly = new AppIconCache(directory: null, capacity: 2);
        foreach (var identity in identities)
            Assert.NotNull(memoryOnly.Get(identity, () => { extractions++; return Png; }));
        Assert.Equal(3, extractions);

        Assert.NotNull(memoryOnly.Get(identities[0], () => { extractions++; return Png; }));
        Assert.Equal(4, extractions);

        var directory = NewDirectory();
        var diskBacked = new AppIconCache(directory, capacity: 2);
        int diskWrites = 0;
        foreach (var identity in identities)
            Assert.NotNull(diskBacked.Get(identity, () => PngWith((byte)++diskWrites)));
        Assert.Equal(2, Directory.GetFiles(directory, "*.png").Length);
    }

    [Fact]
    public void Disk_io_errors_fall_back_to_the_extracted_bytes()
    {
        var directory = NewDirectory();
        var blocked = Path.Combine(directory, "cache-is-a-file");
        File.WriteAllText(blocked, "not a directory");
        var cache = new AppIconCache(blocked, capacity: 2);
        var identity = new AppIconIdentity(@"C:\apps\demo.exe", "1:100");
        int extractions = 0;

        var result = cache.Get(identity, () => { extractions++; return Png; });
        var again = cache.Get(identity, () => { extractions++; return null; });

        Assert.Equal(Png, result);
        Assert.Equal(Png, again);
        Assert.Equal(1, extractions);
        Assert.Equal("not a directory", File.ReadAllText(blocked));
    }
}
