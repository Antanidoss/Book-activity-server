using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;

namespace BookActivity.Domain.Test;

internal sealed class TelegramOidcBackchannel : HttpMessageHandler
{
    public const string Issuer = "https://oauth.telegram.org";
    public const string ClientId = "123456";
    public const string Callback = "https://frontend.example/api/signin-telegram";
    private readonly RSA _key = RSA.Create(2048);

    public string Nonce
    {
        get;
        set;
    }

    public string Challenge
    {
        get;
        set;
    }

    public string Failure
    {
        get;
        set;
    }

    public long Id { get; set; } = 5000000001;

    public int Exchanges
    {
        get;
        private set;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var url = request.RequestUri.AbsoluteUri;
        if (url == Issuer + "/.well-known/openid-configuration")
        {
            return Json(new
            {
                issuer = Issuer,
                authorization_endpoint = Issuer + "/auth",
                token_endpoint = Issuer + "/token",
                jwks_uri = Issuer + "/.well-known/jwks.json"
            });
        }

        var key = new RsaSecurityKey(_key) { KeyId = "telegram" };
        if (url == Issuer + "/.well-known/jwks.json")
        {
            var publicKey = new RsaSecurityKey(_key.ExportParameters(false)) { KeyId = key.KeyId };
            return Json(new
            {
                keys = new[] { JsonWebKeyConverter.ConvertFromRSASecurityKey(publicKey) }
            });
        }

        Assert.That(url, Is.EqualTo(Issuer + "/token"));
        Assert.That(request.Headers.Authorization?.ToString(),
            Is.EqualTo("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(ClientId + ":secret"))));
        var form = QueryHelpers.ParseQuery(await request.Content.ReadAsStringAsync(ct));
        Assert.That(form.ContainsKey("client_secret"), Is.False);
        Assert.That(form["redirect_uri"].ToString(), Is.EqualTo(Callback));
        var verifier = Encoding.ASCII.GetBytes(form["code_verifier"].ToString());
        Assert.That(WebEncoders.Base64UrlEncode(SHA256.HashData(verifier)), Is.EqualTo(Challenge));
        Exchanges++;
        var claims = new Dictionary<string, object>
        {
            ["nonce"] = Failure == "nonce" ? "other" : Nonce,
            ["sub"] = "9999999999999",
            ["email"] = "test@example.com"
        };
        if (Failure != "id")
        {
            claims["id"] = Id;
        }

        using var other = Failure == "signature" ? RSA.Create(2048) : null;
        var jwt = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Failure == "issuer" ? "https://example.org" : Issuer,
            Audience = Failure == "audience" ? "654321" : ClientId,
            IssuedAt = DateTime.UtcNow.AddMinutes(-5),
            NotBefore = DateTime.UtcNow.AddMinutes(-5),
            Expires = DateTime.UtcNow.AddMinutes(Failure == "expired" ? -2 : 5),
            Claims = claims,
            SigningCredentials = new SigningCredentials(other == null ? key :
                new RsaSecurityKey(other) { KeyId = key.KeyId }, SecurityAlgorithms.RsaSha256)
        });
        return Json(new
        {
            access_token = "test",
            token_type = "Bearer",
            id_token = jwt
        });
    }

    private static HttpResponseMessage Json(object content) =>
        new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(content)
        };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _key.Dispose();
        }

        base.Dispose(disposing);
    }
}
