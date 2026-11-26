using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Media;
using ratisparapi.Application.Features.Profiles;
using ratisparapi.Application.Options;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Infrastructure.Storage;

namespace ratisparapi.Tests.Unit;

public sealed class MediaAndPrivacyTests
{
    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0 }, MediaKind.Image, "jpeg")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 }, MediaKind.Image, "png")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50 }, MediaKind.Image, "webp")]
    [InlineData(new byte[] { 0, 0, 0, 0x18, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D }, MediaKind.Video, "mp4")]
    [InlineData(new byte[] { 0, 0, 0, 0x18, 0x66, 0x74, 0x79, 0x70, 0x4D, 0x34, 0x41, 0x20 }, MediaKind.Audio, "m4a")]
    [InlineData(new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0, 0, 0, 0, 0, 0, 0, 0 }, MediaKind.Video, "webm")]
    [InlineData(new byte[] { 0x4F, 0x67, 0x67, 0x53, 0, 0, 0, 0, 0, 0, 0, 0 }, MediaKind.Audio, "ogg")]
    [InlineData(new byte[] { 0x49, 0x44, 0x33, 4, 0, 0, 0, 0, 0, 0, 0, 0 }, MediaKind.Audio, "mp3")]
    public void File_signatures_are_detected_from_content(byte[] header, MediaKind kind, string format)
    {
        var detected = FileSignatures.Detect(header);
        Assert.NotNull(detected);
        Assert.Equal(kind, detected!.Kind);
        Assert.Equal(format, detected.Format);
    }

    [Fact]
    public void Executables_and_scripts_are_not_recognised_as_media()
    {
        Assert.Null(FileSignatures.Detect("MZ\u0090\0\u0003\0\0\0\u0004\0\0\0"u8));   // Windows PE
        Assert.Null(FileSignatures.Detect("<?php echo 1; ?>"u8));
        Assert.Null(FileSignatures.Detect("%PDF-1.7 abcdefg"u8));
    }

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("..\\secret.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("Images/../../outside.jpg")]
    [InlineData("")]
    public void Storage_keys_cannot_escape_the_storage_root(string key)
    {
        var root = Path.Combine(Path.GetTempPath(), "ratispar-tests-root");
        Assert.Throws<InvalidOperationException>(() => StoragePaths.Resolve(root, key));
    }

    [Fact]
    public void Valid_storage_key_resolves_inside_root()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ratispar-tests-root"));
        var resolved = StoragePaths.Resolve(root, "Images/Profiles/2026/11/abc.jpg");
        Assert.StartsWith(root, resolved);
    }

    [Fact]
    public async Task Temp_store_refuses_bytes_beyond_the_declared_size()
    {
        var env = new TestHostEnvironment(Path.Combine(Path.GetTempPath(), "ratispar-tests-" + Guid.NewGuid().ToString("N")));
        var paths = new StoragePaths(Options.Create(new FileStorageOptions { RootPath = "Storage" }), env);
        var store = new LocalUploadTempStore(paths);
        await using var data = new MemoryStream(new byte[2048]);
        await Assert.ThrowsAsync<PayloadTooLargeException>(() => store.WriteAsync("uploads/x.part", 0, data, 1024));
    }

    [Fact]
    public void Public_location_is_coarse_and_stable_within_the_grid()
    {
        const double lat = 52.520008, lon = 13.404954, grid = 0.01;
        for (var i = 0; i < 500; i++)
        {
            var c = ProfileService.CoarsePublicCoordinate(lat, lon, grid);
            var km = GeoMath.HaversineKm(lat, lon, c.Y, c.X);
            Assert.True(km < 1.6, $"public point {km:0.00} km away is outside the expected jitter radius");
        }
        // Distinct calls produce different offsets, so the precise point is never exposed directly.
        var a = ProfileService.CoarsePublicCoordinate(lat, lon, grid);
        Assert.False(a.Y == lat && a.X == lon);
    }

    [Theory]
    [InlineData(0.2, 1)]
    [InlineData(1.0, 1)]
    [InlineData(1.01, 2)]
    [InlineData(12.4, 13)]
    public void Displayed_distance_is_whole_kilometres_and_never_below_one(double km, int expected) =>
        Assert.Equal(expected, GeoMath.DisplayKm(km));

    [Fact]
    public void Time_cursor_round_trips_and_rejects_tampering()
    {
        var c = new TimeCursor(new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc), [Guid.NewGuid(), Guid.NewGuid()]);
        var decoded = TimeCursor.Decode(c.Encode())!;
        Assert.Equal(c.Timestamp, decoded.Timestamp);
        Assert.Equal(c.TieIds, decoded.TieIds);
        Assert.Throws<RequestValidationException>(() => TimeCursor.Decode("not-a-cursor"));
    }

    private sealed class TestHostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "tests";
        public string ContentRootPath { get; set; } = Directory.CreateDirectory(root).FullName;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
