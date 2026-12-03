using System.Reflection;
using Microsoft.Extensions.Options;
using Dayanak.Options;

namespace Dayanak.Api;

/// <summary>
/// robots.txt, sitemap.xml and llms.txt. A company's own install is private by default: crawlers are turned away and
/// pages are marked noindex. Only an instance with <see cref="DayanakOptions.PublicUrl"/> (the public demo) is indexable.
/// </summary>
public static class Discovery
{
    /// <summary>Pages listed in the sitemap, relative to the public address.</summary>
    internal static readonly string[] Pages = ["", "nasil-calisir.html"];

    private static readonly Lazy<string> LlmsTemplate = new(() =>
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Dayanak.Api.llms.txt")
            ?? throw new InvalidOperationException("Embedded llms.txt is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    /// <summary>The public address with exactly one trailing slash, or null when the instance is private.</summary>
    internal static string? BaseUrl(DayanakOptions options) =>
        string.IsNullOrWhiteSpace(options.PublicUrl) ? null : options.PublicUrl.Trim().TrimEnd('/') + "/";

    internal static string RobotsTxt(string? baseUrl) => baseUrl is null
        ? "User-agent: *\nDisallow: /\n"
        : $"User-agent: *\nAllow: /\nDisallow: /api/\n\nSitemap: {baseUrl}sitemap.xml\n";

    internal static string SitemapXml(string baseUrl) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n"
        + string.Concat(Pages.Select(p => $"  <url><loc>{baseUrl}{p}</loc></url>\n"))
        + "</urlset>\n";

    internal static string LlmsTxt(string baseUrl) => LlmsTemplate.Value.Replace("{{baseUrl}}", baseUrl, StringComparison.Ordinal);

    /// <summary>Marks every response of a private instance as not for search engines.</summary>
    public static IApplicationBuilder UseNoIndexUnlessPublic(this IApplicationBuilder app, DayanakOptions options) =>
        BaseUrl(options) is not null ? app : app.Use((ctx, next) =>
        {
            ctx.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            return next(ctx);
        });

    public static void MapDiscovery(this WebApplication app)
    {
        app.MapGet("/robots.txt", (IOptions<DayanakOptions> o) => Results.Text(RobotsTxt(BaseUrl(o.Value)), "text/plain; charset=utf-8"))
            .ExcludeFromDescription();
        app.MapGet("/sitemap.xml", (IOptions<DayanakOptions> o) => BaseUrl(o.Value) is { } url
            ? Results.Text(SitemapXml(url), "application/xml; charset=utf-8")
            : Results.NotFound()).ExcludeFromDescription();
        app.MapGet("/llms.txt", (IOptions<DayanakOptions> o) => BaseUrl(o.Value) is { } url
            ? Results.Text(LlmsTxt(url), "text/plain; charset=utf-8")
            : Results.NotFound()).ExcludeFromDescription();
    }
}
