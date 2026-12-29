using System.Net;
using System.Text.Json;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

[Collection(PostgresCollection.Name)]
public sealed class ProfileOpenApiTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Document_DescribesBothOperations()
    {
        await using var factory = ApiFactory.Create(postgres, confirmation: false);
        await using var development = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = development.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        using var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var profile = paths.GetProperty("/users/{userId}").GetProperty("get").GetProperty("responses");
        var photo = paths.GetProperty("/users/{userId}/photo").GetProperty("get").GetProperty("responses");
        string[] statuses = ["200", "400", "401", "403", "404", "429", "503"];
        Assert.All(statuses, s => Assert.True(profile.TryGetProperty(s, out _), $"profile {s}"));
        Assert.All(statuses, s => Assert.True(photo.TryGetProperty(s, out _), $"photo {s}"));
        Assert.True(photo.GetProperty("200").GetProperty("content").TryGetProperty("image/webp", out _));
    }
}
