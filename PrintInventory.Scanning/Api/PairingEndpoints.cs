using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using PrintInventory.Scanning.Scans;
using PrintInventory.Scanning.Security;

namespace PrintInventory.Scanning.Api;

public record PairRequest(string? Code, string? DeviceName);

public static class PairingEndpoints
{
    public static void MapPairingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/status", (HttpContext context, PairingService pairing, IReconstructionEngine engine) =>
            Results.Ok(new
            {
                paired = pairing.IsValidToken(context.Request.Cookies[AccessMiddleware.TokenCookie]),
                engineReady = engine.UnavailableReason == null,
                engineMessage = engine.UnavailableReason
            }));

        app.MapPost("/api/pair", (PairRequest request, HttpContext context, PairingService pairing) =>
        {
            string? token = pairing.TryPair(request.Code, request.DeviceName);
            if (token == null)
            {
                return Results.Json(new { error = "Kod yanlış veya süresi dolmuş." }, statusCode: 401);
            }

            context.Response.Cookies.Append(AccessMiddleware.TokenCookie, token, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                MaxAge = TimeSpan.FromDays(365)
            });
            return Results.Ok(new { paired = true });
        });
    }
}
