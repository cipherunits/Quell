using System.Net;
using System.Text;
using System.Text.Json;
using Quell.Models;
using Quell.Services;

namespace Quell.Tests.Services;

public class AppUpdateServiceTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public List<Uri?> RequestedUris { get; } = new();

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestedUris.Add(request.RequestUri);
            return Task.FromResult(_handler(request));
        }
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Theory]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData("V2.0.1", 2, 0, 1)]
    [InlineData("1.4.5", 1, 4, 5)]
    [InlineData("v1.2", 1, 2, 0)]
    [InlineData("3", 3, 0, 0)]
    [InlineData("v1.2.3-beta.1", 1, 2, 3)]
    [InlineData("v2.3.4+build.42", 2, 3, 4)]
    [InlineData("v1.2.3-rc1+sha.abc", 1, 2, 3)]
    [InlineData("  v4.5.6  ", 4, 5, 6)]
    public void TryParseVersion_ValidTags_ReturnsNormalizedVersion(string tag, int maj, int min, int build)
    {
        var ok = AppUpdateService.TryParseVersion(tag, out var version);

        Assert.True(ok);
        Assert.Equal(new Version(maj, min, build), version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("v")]
    [InlineData("alpha")]
    [InlineData("release-next")]
    [InlineData("v1.x.0")]
    public void TryParseVersion_InvalidTags_ReturnsFalse(string? tag)
    {
        var ok = AppUpdateService.TryParseVersion(tag, out var version);

        Assert.False(ok);
        Assert.Null(version);
    }

    [Theory]
    [InlineData("Quell v2.5.1 Released", 2, 5, 1)]
    [InlineData("Build 1.8 is out now!", 1, 8, 0)]
    [InlineData("See notes for version 3.1.4.", 3, 1, 4)]
    public void TryParseVersionFromNameOrBody_ContainsVersion_ExtractsIt(string text, int maj, int min, int build)
    {
        var ok = AppUpdateService.TryParseVersionFromNameOrBody(text, out var version);

        Assert.True(ok);
        Assert.Equal(new Version(maj, min, build), version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("No numeric version here")]
    public void TryParseVersionFromNameOrBody_NoVersion_ReturnsFalse(string? text)
    {
        var ok = AppUpdateService.TryParseVersionFromNameOrBody(text, out var version);

        Assert.False(ok);
        Assert.Null(version);
    }

    [Fact]
    public void ParseReleaseElement_DraftRelease_ReturnsNull()
    {
        var svc = new AppUpdateService(new HttpClient(new StubHttpMessageHandler(_ => JsonResponse("{}"))));
        using var doc = JsonDocument.Parse("""
            {
              "draft": true,
              "tag_name": "v99.0.0",
              "name": "Draft Release",
              "body": "Internal",
              "html_url": "https://example.com/release"
            }
            """);

        Assert.Null(svc.ParseReleaseElement(doc.RootElement));
    }

    [Fact]
    public void ParseReleaseElement_ValidNewerRelease_ParsesAllFields()
    {
        var svc = new AppUpdateService(new HttpClient(new StubHttpMessageHandler(_ => JsonResponse("{}"))));
        using var doc = JsonDocument.Parse("""
            {
              "draft": false,
              "tag_name": "v99.2.3",
              "name": "Major Update",
              "body": "Fixes and features",
              "html_url": "https://github.com/cipherunits/Quell/releases/tag/v99.2.3",
              "published_at": "2026-12-01T12:00:00Z"
            }
            """);

        var model = svc.ParseReleaseElement(doc.RootElement);

        Assert.NotNull(model);
        Assert.Equal("v99.2.3", model!.TagName);
        Assert.Equal("Major Update", model.Name);
        Assert.Equal("Fixes and features", model.Body);
        Assert.Equal("https://github.com/cipherunits/Quell/releases/tag/v99.2.3", model.HtmlUrl);
        Assert.Equal("2026-12-01T12:00:00Z", model.PublishedAt);
        Assert.Equal(new Version(99, 2, 3), model.ParsedVersion);
        Assert.True(model.IsNewer);
    }

    [Fact]
    public void ParseReleaseElement_NonVersionTag_FallsBackToNameOrBody()
    {
        var svc = new AppUpdateService(new HttpClient(new StubHttpMessageHandler(_ => JsonResponse("{}"))));
        using var doc = JsonDocument.Parse("""
            {
              "draft": false,
              "tag_name": "latest-nightly",
              "name": "Quell 50.1.0",
              "body": "Release notes"
            }
            """);

        var model = svc.ParseReleaseElement(doc.RootElement);

        Assert.NotNull(model);
        Assert.Equal(new Version(50, 1, 0), model!.ParsedVersion);
        Assert.True(model.IsNewer);
    }

    [Fact]
    public void ParseReleaseElement_SameOrOlderVersion_SetsIsNewerFalse()
    {
        var svc = new AppUpdateService(new HttpClient(new StubHttpMessageHandler(_ => JsonResponse("{}"))));
        using var doc = JsonDocument.Parse("""
            {
              "draft": false,
              "tag_name": "v0.0.1",
              "name": "Old Release"
            }
            """);

        var model = svc.ParseReleaseElement(doc.RootElement);

        Assert.NotNull(model);
        Assert.False(model!.IsNewer);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_NewerLatestRelease_SetsStateAndFiresEvent()
    {
        var handler = new StubHttpMessageHandler(_ => JsonResponse("""
            {
              "draft": false,
              "tag_name": "v99.0.0",
              "name": "Quell v99",
              "body": "Huge update",
              "html_url": "https://github.com/cipherunits/Quell/releases/tag/v99.0.0",
              "published_at": "2026-12-20T00:00:00Z"
            }
            """));
        using var client = new HttpClient(handler);
        var svc = new AppUpdateService(client);

        UpdateReleaseModel? notified = null;
        svc.UpdateAvailable += (_, r) => notified = r;

        var result = await svc.CheckForUpdatesAsync(isManualCheck: true);

        Assert.NotNull(result);
        Assert.True(result!.IsNewer);
        Assert.True(svc.IsUpdateAvailable);
        Assert.Same(result, svc.LatestRelease);
        Assert.Same(result, notified);
        Assert.Single(handler.RequestedUris);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_LatestNotNewer_FallsBackToAllReleasesAndPicksHighest()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/releases/latest", StringComparison.Ordinal))
            {
                return JsonResponse("""{ "draft": false, "tag_name": "v0.0.1", "name": "Old" }""");
            }
            return JsonResponse("""
                [
                  { "draft": true, "tag_name": "v100.0.0", "name": "Draft" },
                  { "draft": false, "tag_name": "v55.0.0", "name": "Lower" },
                  { "draft": false, "tag_name": "v88.3.0", "name": "Highest Published" }
                ]
                """);
        });
        using var client = new HttpClient(handler);
        var svc = new AppUpdateService(client);

        var result = await svc.CheckForUpdatesAsync();

        Assert.NotNull(result);
        Assert.Equal("v88.3.0", result!.TagName);
        Assert.True(svc.IsUpdateAvailable);
        Assert.Equal(2, handler.RequestedUris.Count);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_HttpError_ClearsStateAndReturnsNull()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        using var client = new HttpClient(handler);
        var svc = new AppUpdateService(client);
        svc.SimulateUpdateAvailable("v99.0.0");

        var result = await svc.CheckForUpdatesAsync();

        Assert.Null(result);
        Assert.False(svc.IsUpdateAvailable);
        Assert.Null(svc.LatestRelease);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_NetworkException_ReturnsNullSafely()
    {
        var handler = new StubHttpMessageHandler(_ => throw new HttpRequestException("offline"));
        using var client = new HttpClient(handler);
        var svc = new AppUpdateService(client);

        var result = await svc.CheckForUpdatesAsync();

        Assert.Null(result);
        Assert.False(svc.IsUpdateAvailable);
        Assert.Null(svc.LatestRelease);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_NoNewerReleaseAnywhere_ReturnsNullAndClearsState()
    {
        var handler = new StubHttpMessageHandler(req =>
            req.RequestUri!.AbsolutePath.EndsWith("/releases/latest", StringComparison.Ordinal)
                ? JsonResponse("""{ "draft": false, "tag_name": "v0.1.0" }""")
                : JsonResponse("""[{ "draft": false, "tag_name": "v0.2.0" }]"""));
        using var client = new HttpClient(handler);
        var svc = new AppUpdateService(client);

        var result = await svc.CheckForUpdatesAsync();

        Assert.Null(result);
        Assert.False(svc.IsUpdateAvailable);
    }

    [Fact]
    public void SimulateUpdateAvailable_AndReset_ManageStateAndEvent()
    {
        var svc = new AppUpdateService(new HttpClient(new StubHttpMessageHandler(_ => JsonResponse("{}"))));
        UpdateReleaseModel? captured = null;
        svc.UpdateAvailable += (_, r) => captured = r;

        svc.SimulateUpdateAvailable("v9.8.7", "Custom Title", "Custom Notes", "https://example.com/v9");

        Assert.True(svc.IsUpdateAvailable);
        Assert.NotNull(svc.LatestRelease);
        Assert.Equal("v9.8.7", svc.LatestRelease!.TagName);
        Assert.Equal("Custom Title", svc.LatestRelease.Name);
        Assert.Equal("Custom Notes", svc.LatestRelease.Body);
        Assert.Equal("https://example.com/v9", svc.LatestRelease.HtmlUrl);
        Assert.Equal(new Version(9, 8, 7), svc.LatestRelease.ParsedVersion);
        Assert.Same(svc.LatestRelease, captured);

        svc.Reset();

        Assert.False(svc.IsUpdateAvailable);
        Assert.False(svc.IsCornerBadgeVisible);
        Assert.Null(svc.LatestRelease);
    }
}
