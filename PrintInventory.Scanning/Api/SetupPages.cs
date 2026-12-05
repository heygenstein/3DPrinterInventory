using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace PrintInventory.Scanning.Api;

// /setup on the phone, over plain HTTP: install the certificate so the camera can be used (HTTPS).
public static class SetupPages
{
    public static void MapSetupPages(this IEndpointRouteBuilder app)
    {
        app.MapGet("/rootCA.crt", (ServerOptions options) => File.Exists(options.RootCertificateFile)
            ? Results.File(options.RootCertificateFile, "application/x-x509-ca-cert", "MeshCep-rootCA.crt")
            : Results.NotFound());

        app.MapGet("/setup", (HttpRequest request, ServerOptions options) =>
        {
            string appUrl = $"https://{WebUtility.HtmlEncode(request.Host.Host)}:{options.HttpsPort}";
            return Results.Content($$"""
                <!doctype html>
                <html lang="tr">
                <head>
                  <meta charset="utf-8">
                  <meta name="viewport" content="width=device-width, initial-scale=1">
                  <title>MeshCep kurulumu</title>
                  <style>
                    body { font: 17px/1.5 system-ui, sans-serif; max-width: 34rem; margin: 2rem auto; padding: 0 1rem;
                           background: #0d0f14; color: #e8ecf2; }
                    a { color: #00d4ff; }
                    li { margin-bottom: .5rem; }
                  </style>
                </head>
                <body>
                  <h1>MeshCep kurulumu</h1>
                  <p>Kameranın çalışması için telefonunuz bu bilgisayarın sertifikasına güvenmeli. Bu işlem bir kez yapılır.</p>
                  <ol>
                    <li><a href="/rootCA.crt">Sertifikayı indir</a> ve "İzin Ver" deyin. (Safari ile açın.)</li>
                    <li>Ayarlar → üstte <b>İndirilen Profil</b> → <b>Yükle</b>.</li>
                    <li>Ayarlar → Genel → Hakkında → en altta <b>Sertifika Güven Ayarları</b> → <b>mkcert</b> satırını açın.</li>
                    <li>Safari'de <a href="{{appUrl}}">{{appUrl}}</a> adresini açın. Uyarı çıkmamalı.</li>
                    <li>Paylaş düğmesi → <b>Ana Ekrana Ekle</b> → ad: <b>MeshCep</b>.</li>
                    <li>Ana ekrandaki MeshCep'i açın ve Baskı Envanteri'ndeki (Telefon) 6 haneli kodu girin.</li>
                  </ol>
                </body>
                </html>
                """, "text/html; charset=utf-8");
        });
    }
}
