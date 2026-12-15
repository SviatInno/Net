using System.Net;
using System.Text.Json;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>The OpenAPI document (Development only) describes the RBAC admin API.</summary>
[Collection(PostgresCollection.Name)]
public sealed class RbacOpenApiTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Document_ListsEveryAdminOperation()
    {
        await using var factory = ApiFactory.Create(postgres, confirmation: false);
        await using var development = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = postgres.ConnectionString,
            }));
        });
        using var client = development.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        using var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var operations = paths.EnumerateObject()
            .Where(p => p.Name.StartsWith("/admin/rbac", StringComparison.Ordinal))
            .SelectMany(p => p.Value.EnumerateObject().Select(o => $"{o.Name.ToUpperInvariant()} {p.Name}"))
            .Order()
            .ToArray();

        Assert.Equal(
            [
                "DELETE /admin/rbac/grants/{grantId}",
                "DELETE /admin/rbac/permissions/{permissionId}",
                "DELETE /admin/rbac/roles/{roleId}",
                "GET /admin/rbac/grants",
                "GET /admin/rbac/permissions",
                "GET /admin/rbac/roles",
                "GET /admin/rbac/users/{userId}/roles",
                "POST /admin/rbac/grants",
                "POST /admin/rbac/permissions",
                "POST /admin/rbac/roles",
                "PUT /admin/rbac/grants/{grantId}",
                "PUT /admin/rbac/permissions/{permissionId}",
                "PUT /admin/rbac/roles/{roleId}",
                "PUT /admin/rbac/users/{userId}/roles",
            ],
            operations);
        Assert.Contains("409", paths.GetProperty("/admin/rbac/roles").GetProperty("post").GetProperty("responses").EnumerateObject().Select(r => r.Name));
    }
}
