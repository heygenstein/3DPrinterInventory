using PrintInventory.Scanning;
using PrintInventory.Scanning.Scans;

namespace PrintInventory.Tests;

public class ScanStoreTests : IDisposable
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14];

    private readonly string folder = Directory.CreateTempSubdirectory("meshcep-test-").FullName;
    private readonly ScanStore store;

    public ScanStoreTests() => store = new ScanStore(new ServerOptions { DataFolder = folder });

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private Task<string?> Add(Scan scan, string name, byte[] bytes) =>
        store.AddPhotoAsync(scan, name, new MemoryStream(bytes), bytes.Length, CancellationToken.None);

    [Fact]
    public async Task The_server_chooses_the_file_name_and_keeps_the_bytes()
    {
        Scan scan = store.Create("Vazo");

        Assert.Null(await Add(scan, @"..\..\evil.JPG", Jpeg));

        string saved = Assert.Single(Directory.GetFiles(store.OriginalsFolder(scan.Id)));
        Assert.Equal("0001.jpg", Path.GetFileName(saved));
        Assert.Equal(Jpeg, File.ReadAllBytes(saved));
    }

    [Theory]
    [InlineData("photo.exe")]
    [InlineData("photo.heic")] // extension does not match the content
    [InlineData("photo")]
    public async Task Wrong_types_are_refused(string name)
    {
        Scan scan = store.Create(null);

        Assert.NotNull(await Add(scan, name, Jpeg));
        Assert.Equal(0, store.PhotoCount(scan.Id));
    }

    [Fact]
    public void Heic_is_recognised_by_its_brand()
    {
        byte[] heic = [0, 0, 0, 0x18, .. "ftypheic"u8, 0, 0, 0, 0];

        Assert.Equal(".heic", PhotoType.Detect("IMG_1.HEIC", heic));
    }

    [Theory]
    [InlineData("..")]
    [InlineData(@"..\..\Windows")]
    [InlineData("0123")]
    public void Bad_ids_find_nothing(string id) => Assert.Null(store.Find(id));

    [Fact]
    public void Delete_removes_the_scan()
    {
        Scan scan = store.Create("Silinecek");

        store.Delete(scan);

        Assert.Empty(store.List());
    }
}
