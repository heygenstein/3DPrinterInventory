using System.Net;
using Microsoft.AspNetCore.Http;

namespace PrintInventory.Scanning.Security;

// All access rules in one place. Order: network, host name, HTTPS, forged requests, pairing.
// The PC itself uses the desktop app, so the server has no PC-only pages.
public class AccessMiddleware(RequestDelegate next, LanAccess lan, PairingService pairing)
{
    public const string TokenCookie = "meshcep_device";

    // A web page from another site cannot add a custom header without permission (CORS),
    // so requiring it on every change protects against forged requests.
    public const string ClientHeader = "X-MeshCep";

    public async Task InvokeAsync(HttpContext context)
    {
        HttpRequest request = context.Request;
        IPAddress? remote = context.Connection.RemoteIpAddress;

        if (!lan.IsAllowedRemote(remote) || !lan.IsAllowedHost(request.Host.Host))
        {
            await Reject(context, StatusCodes.Status403Forbidden, "Yalnızca ev ağından erişilebilir.");
            return;
        }

        // Plain HTTP serves only the certificate setup page; the camera needs HTTPS.
        string path = request.Path.Value ?? "/";
        if (!request.IsHttps && path is not ("/setup" or "/rootCA.crt"))
        {
            context.Response.Redirect("/setup");
            return;
        }

        bool isChange = !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method);
        if (isChange && !request.Headers.ContainsKey(ClientHeader))
        {
            await Reject(context, StatusCodes.Status400BadRequest, "Geçersiz istek.");
            return;
        }

        // Everything under /api needs a paired device, except pairing itself and the status check.
        bool needsDevice = request.Path.StartsWithSegments("/api") && path is not ("/api/pair" or "/api/status");
        if (needsDevice && !pairing.IsValidToken(request.Cookies[TokenCookie]))
        {
            await Reject(context, StatusCodes.Status401Unauthorized, "Önce eşleştirme yapın.");
            return;
        }

        context.Response.Headers.XContentTypeOptions = "nosniff";
        await next(context);
    }

    private static Task Reject(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new { error = message });
    }
}
