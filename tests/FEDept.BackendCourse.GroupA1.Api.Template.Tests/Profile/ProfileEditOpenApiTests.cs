using System.Net;
using System.Text.Json;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

[Collection(PostgresCollection.Name)]
public sealed class ProfileEditOpenApiTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Document_DescribesEveryChangeOperation()
    {
        await using var factory = ApiFactory.Create(postgres, confirmation: false);
        await using var development = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = development.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        using var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var operations = new (string Path, string Method, string[] Statuses)[]
        {
            ("/users/{userId}", "patch", ["200", "400", "403", "404", "409", "415", "429"]),
            ("/users/{userId}/photo", "put", ["200", "400", "403", "404", "409", "413", "415", "429", "503"]),
            ("/users/{userId}/photo", "delete", ["204", "403", "404", "409"]),
            ("/users/{userId}/email-change", "post", ["202", "400", "403", "409", "429", "503"]),
            ("/users/{userId}/email-change/resend", "post", ["202", "429"]),
            ("/users/{userId}/email-change/confirm", "post", ["200", "400", "409"]),
        };
        foreach (var (path, method, statuses) in operations)
        {
            var responses = paths.GetProperty(path).GetProperty(method).GetProperty("responses");
            Assert.All(statuses, s => Assert.True(responses.TryGetProperty(s, out _), $"{method} {path} {s}"));
        }

        Assert.True(paths.GetProperty("/users/{userId}/photo").GetProperty("put").GetProperty("requestBody")
            .GetProperty("content").TryGetProperty("multipart/form-data", out _));
    }
}
