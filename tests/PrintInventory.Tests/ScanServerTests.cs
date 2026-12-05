using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using PrintInventory.Geometry;
using PrintInventory.Scanning;

namespace PrintInventory.Tests;

// Starts the real phone server and talks to it like the phone does.
public class ScanServerTests : IAsyncLifetime
{
    private const int HttpPort = 17081, HttpsPort = 17444; // not the app's ports, so a running app does not disturb

    private class FakeInventory : IInventoryLink
    {
        public List<NewModel> Added { get; } = [];
        public BedSize GetBedSize() => new(220, 220, 270);
        public Task<int> AddModelAsync(NewModel model, CancellationToken cancel)
        {
            Added.Add(model);
            return Task.FromResult(7);
        }
    }

    private readonly string folder = Directory.CreateTempSubdirectory("printinventory-server-").FullName;
    private readonly FakeInventory inventory = new();
    private ScanServer server = null!;
    private HttpClient client = null!;

    public async Task InitializeAsync()
    {
        var options = new ServerOptions { DataFolder = folder, HttpPort = HttpPort, HttpsPort = HttpsPort };
        WriteTestCertificate(options);
        server = new ScanServer(options, inventory);
        await server.StartAsync();

        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
            AllowAutoRedirect = false,
            CookieContainer = new CookieContainer()
        };
        client = new HttpClient(handler) { BaseAddress = new Uri($"https://localhost:{HttpsPort}") };
        client.DefaultRequestHeaders.Add("X-MeshCep", "1");
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await server.DisposeAsync();
        Directory.Delete(folder, recursive: true);
    }

    private static void WriteTestCertificate(ServerOptions options)
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 certificate = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        Directory.CreateDirectory(options.CertificateFolder);
        File.WriteAllText(options.CertificateFile, certificate.ExportCertificatePem());
        File.WriteAllText(options.KeyFile, key.ExportPkcs8PrivateKeyPem());
    }

    [Fact]
    public async Task Plain_http_only_serves_the_setup_page()
    {
        using var plain = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });

        HttpResponseMessage setup = await plain.GetAsync($"http://localhost:{HttpPort}/setup");
        HttpResponseMessage api = await plain.GetAsync($"http://localhost:{HttpPort}/api/scans");

        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        Assert.Contains("Sertifikayı indir", await setup.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, api.StatusCode);
    }

    [Fact]
    public async Task The_phone_app_is_served_and_needs_pairing()
    {
        string page = await client.GetStringAsync("/");
        HttpResponseMessage scans = await client.GetAsync("/api/scans");

        Assert.Contains("MeshCep", page);
        Assert.Equal(HttpStatusCode.Unauthorized, scans.StatusCode);
    }

    [Fact]
    public async Task Requests_without_the_app_header_are_refused()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/pair") { Content = JsonContent.Create(new { code = "000000" }) };
        request.Headers.Remove("X-MeshCep");
        using var bare = new HttpClient(new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
        }) { BaseAddress = client.BaseAddress };

        HttpResponseMessage response = await bare.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_scan_goes_from_stl_upload_to_the_inventory()
    {
        // Pair with the code the PC shows.
        string code = server.Pairing.CurrentCode().Code;
        (await client.PostAsJsonAsync("/api/pair", new { code, deviceName = "Test" })).EnsureSuccessStatusCode();

        JsonElement scan = await Json(await client.PostAsJsonAsync("/api/scans", new { name = "Vazo" }));
        string id = scan.GetProperty("id").GetString()!;

        // Without an engine, making a model from photos explains what to do.
        HttpResponseMessage process = await client.PostAsync($"/api/scans/{id}/process", null);
        Assert.Equal(HttpStatusCode.BadRequest, process.StatusCode);

        // A ready STL instead.
        var stl = new MemoryStream();
        StlFile.WriteBinary(stl, TestMeshes.Box(Vector3.Zero, new Vector3(3, 2, 1)));
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(stl.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "model", "vazo.stl");
        JsonElement ready = await Json(await client.PostAsync($"/api/scans/{id}/model", form));
        Assert.Equal("Ready", ready.GetProperty("state").GetString());

        HttpResponseMessage preview = await client.GetAsync($"/api/scans/{id}/preview.png");
        Assert.Equal("image/png", preview.Content.Headers.ContentType?.MediaType);

        JsonElement scaled = await Json(await client.PostAsJsonAsync($"/api/scans/{id}/scale", new { longestSideMm = 90 }));
        Assert.Equal(90, scaled.GetProperty("model").GetProperty("widthMm").GetDouble(), 1);

        JsonElement sent = await Json(await client.PostAsJsonAsync($"/api/scans/{id}/send", new { name = "Vazo", grams = 30 }));
        Assert.Equal("Sent", sent.GetProperty("state").GetString());
        Assert.Equal(7, sent.GetProperty("modelId").GetInt32());
        Assert.Equal(30, Assert.Single(inventory.Added).Grams);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement;
    }
}
