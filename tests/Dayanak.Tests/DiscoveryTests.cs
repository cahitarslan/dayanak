using Dayanak.Api;
using Dayanak.Options;

namespace Dayanak.Tests;

public class DiscoveryTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Private_instance_turns_crawlers_away(string? publicUrl)
    {
        var baseUrl = Discovery.BaseUrl(new DayanakOptions { PublicUrl = publicUrl });

        Assert.Null(baseUrl);
        Assert.Equal("User-agent: *\nDisallow: /\n", Discovery.RobotsTxt(baseUrl));
    }

    [Theory]
    [InlineData("https://demo.example.com")]
    [InlineData("https://demo.example.com/")]
    [InlineData(" https://demo.example.com// ")]
    public void Public_address_is_normalised_to_one_trailing_slash(string publicUrl) =>
        Assert.Equal("https://demo.example.com/", Discovery.BaseUrl(new DayanakOptions { PublicUrl = publicUrl }));

    [Fact]
    public void Public_robots_allows_pages_hides_the_api_and_points_to_the_sitemap()
    {
        var robots = Discovery.RobotsTxt("https://demo.example.com/");

        Assert.Contains("Allow: /\n", robots);
        Assert.Contains("Disallow: /api/\n", robots);
        Assert.Contains("Sitemap: https://demo.example.com/sitemap.xml", robots);
    }

    [Fact]
    public void Sitemap_lists_every_page_under_the_public_address()
    {
        var xml = Discovery.SitemapXml("https://demo.example.com/");

        Assert.Contains("<loc>https://demo.example.com/</loc>", xml);
        Assert.Contains("<loc>https://demo.example.com/nasil-calisir.html</loc>", xml);
        Assert.Equal(Discovery.Pages.Length, xml.Split("<url>").Length - 1);
    }

    [Fact]
    public void Llms_txt_links_use_the_public_address()
    {
        var text = Discovery.LlmsTxt("https://demo.example.com/");

        Assert.StartsWith("# Dayanak", text);
        Assert.Contains("](https://demo.example.com/nasil-calisir.html)", text);
        Assert.DoesNotContain("{{", text);
    }
}
