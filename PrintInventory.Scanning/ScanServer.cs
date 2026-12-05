using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using PrintInventory.Scanning.Api;
using PrintInventory.Scanning.Scans;
using PrintInventory.Scanning.Security;

namespace PrintInventory.Scanning;

// The phone server (MeshCep), started and stopped by the desktop app.
// Pairing, devices and scans exist also while the server is stopped, so the app can show them.
public sealed class ScanServer : IAsyncDisposable
{
    private readonly IInventoryLink inventory;
    private readonly IReconstructionEngine engine;
    private WebApplication? app;

    public ScanServer(ServerOptions options, IInventoryLink inventory, IReconstructionEngine? engine = null)
    {
        Options = options;
        this.inventory = inventory;
        this.engine = engine ?? new NoReconstructionEngine();
        Directory.CreateDirectory(options.DataFolder);
        Lan = new LanAccess();
        Pairing = new PairingService(options);
        Store = new ScanStore(options);
    }

    public ServerOptions Options { get; }
    public LanAccess Lan { get; }
    public PairingService Pairing { get; }
    public ScanStore Store { get; }
    public bool IsRunning => app != null;
    public bool HttpsEnabled { get; private set; }
    public string? EngineProblem => engine.UnavailableReason;

    // The PC's address in the home network, or null when there is no home network.
    public string? LocalAddress() =>
        Lan.GetLocalNetworks().Select(n => n.Address.ToString())
            .OrderByDescending(a => a.StartsWith("192.168.")).FirstOrDefault();

    public string? SetupUrl() => LocalAddress() is { } ip ? $"http://{ip}:{Options.HttpPort}/setup" : null;

    public string? AppUrl() => LocalAddress() is { } ip ? $"https://{ip}:{Options.HttpsPort}" : null;

    // Throws InvalidOperationException with a Turkish message when the server cannot start.
    public async Task StartAsync()
    {
        if (app != null)
        {
            return;
        }

        X509Certificate2? certificate = LoadCertificate();
        HttpsEnabled = certificate != null;

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Options.WebRootFolder
        });
        builder.Logging.ClearProviders();
        builder.Logging.AddDebug();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Limits.MaxRequestBodySize = ScanStore.MaxPhotoBytes + 1024 * 1024; // raised per upload where needed
            kestrel.Listen(IPAddress.Any, Options.HttpPort);
            if (certificate != null)
            {
                kestrel.Listen(IPAddress.Any, Options.HttpsPort, listen => listen.UseHttps(certificate));
            }
        });

        // The phone app reads states as words ("Ready"), not numbers.
        builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddSingleton(Options);
        builder.Services.AddSingleton(Lan);
        builder.Services.AddSingleton(Pairing);
        builder.Services.AddSingleton(Store);
        builder.Services.AddSingleton(inventory);
        builder.Services.AddSingleton(engine);
        builder.Services.AddSingleton<PhotoPreparer>();
        builder.Services.AddSingleton<ModelProcessor>();
        builder.Services.AddSingleton<ProcessingQueue>();
        builder.Services.AddHostedService(services => services.GetRequiredService<ProcessingQueue>());

        WebApplication built = builder.Build();
        built.UseMiddleware<AccessMiddleware>();
        if (Directory.Exists(Options.WebRootFolder))
        {
            var files = new PhysicalFileProvider(Options.WebRootFolder);
            built.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
            built.UseStaticFiles(new StaticFileOptions { FileProvider = files });
        }
        built.MapPairingEndpoints();
        built.MapScanEndpoints();
        built.MapSetupPages();

        try
        {
            await built.StartAsync();
        }
        catch (IOException error) // Kestrel reports "address already in use" as an IOException
        {
            await built.DisposeAsync();
            throw new InvalidOperationException(
                $"Telefon sunucusu başlatılamadı. {Options.HttpPort} veya {Options.HttpsPort} portunu başka bir program " +
                $"kullanıyor olabilir (ör. eski MeshCep sunucusu açık kaldıysa kapatın).\n\n{error.Message}", error);
        }
        app = built;
    }

    public async Task StopAsync()
    {
        if (app == null)
        {
            return;
        }
        WebApplication running = app;
        app = null;
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            await running.StopAsync(timeout.Token);
        }
        await running.DisposeAsync();
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    // HTTPS needs the certificate made by tools/setup-certs.ps1. Without it only /setup works.
    private X509Certificate2? LoadCertificate()
    {
        if (!File.Exists(Options.CertificateFile) || !File.Exists(Options.KeyFile))
        {
            return null;
        }
        using var pem = X509Certificate2.CreateFromPemFile(Options.CertificateFile, Options.KeyFile);
        // Windows TLS cannot use a key that exists only in memory, so reload it as PKCS#12.
        return X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pkcs12), password: null);
    }
}
