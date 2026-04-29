using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace SupportEngineerChallenge.Tests;

public class TaskApiTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public TaskApiTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task CreateTask_ShouldReturn201_WhenValid()
    {
        var client = _factory.CreateClient();

        var req = new { userId = "user-001", title = "Test task" };

        client.DefaultRequestHeaders.Add("X-Client-Timestamp", DateTime.UtcNow.ToString("O"));

        var res = await client.PostAsJsonAsync("/api/tasks", req);

        res.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    // Regression test for the production 500 (FormatException on DateTime.Parse("")).
    [Fact]
    public async Task CreateTask_ShouldReturn201_WhenXClientTimestampHeaderMissing()
    {
        var client = _factory.CreateClient();

        var req = new { userId = "user-001", title = "Task without timestamp header" };

        var res = await client.PostAsJsonAsync("/api/tasks", req);

        res.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task CreateTask_ShouldReturn201_WhenXClientTimestampHeaderEmpty()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Client-Timestamp", "");

        var req = new { userId = "user-001", title = "Task with empty timestamp header" };

        var res = await client.PostAsJsonAsync("/api/tasks", req);

        res.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task CreateTask_ShouldReturn201_WhenXClientTimestampHeaderMalformed()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Client-Timestamp", "not-a-date");

        var req = new { userId = "user-001", title = "Task with malformed timestamp header" };

        var res = await client.PostAsJsonAsync("/api/tasks", req);

        res.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task CreateTask_ShouldUseProvidedTimestamp_WhenHeaderValid()
    {
        var client = _factory.CreateClient();
        var clientTime = new DateTime(2023, 6, 15, 12, 30, 45, DateTimeKind.Utc);
        client.DefaultRequestHeaders.Add("X-Client-Timestamp", clientTime.ToString("O"));

        var req = new { userId = "user-001", title = "Task with explicit timestamp" };

        var res = await client.PostAsJsonAsync("/api/tasks", req);
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var created = await res.Content.ReadFromJsonAsync<TaskDto>();
        created.Should().NotBeNull();
        created!.CreatedAt.ToUniversalTime().Should().BeCloseTo(clientTime, TimeSpan.FromSeconds(1));
        created.UpdatedAt.ToUniversalTime().Should().BeCloseTo(clientTime, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task CreateTask_ShouldFallBackToServerTime_WhenHeaderMissing()
    {
        var client = _factory.CreateClient();

        var before = DateTime.UtcNow.AddSeconds(-1);

        var req = new { userId = "user-001", title = "Task that should get server time" };
        var res = await client.PostAsJsonAsync("/api/tasks", req);
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var after = DateTime.UtcNow.AddSeconds(1);

        var created = await res.Content.ReadFromJsonAsync<TaskDto>();
        created.Should().NotBeNull();
        created!.CreatedAt.ToUniversalTime().Should().BeOnOrAfter(before).And.BeOnOrBefore(after);
    }

    [Theory]
    [InlineData(null, "Title only")]
    [InlineData("user-001", null)]
    [InlineData("", "Whitespace user")]
    [InlineData("user-001", "   ")]
    public async Task CreateTask_ShouldReturn400_WhenRequiredFieldsMissing(string? userId, string? title)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Client-Timestamp", DateTime.UtcNow.ToString("O"));

        var req = new { userId, title };

        var res = await client.PostAsJsonAsync("/api/tasks", req);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ListTasks_ShouldReturnOnlyRequestedUser()
    {
        var client = _factory.CreateClient();

        var user1 = await client.GetFromJsonAsync<List<TaskDto>>("/api/tasks?userId=user-001&limit=50");
        user1.Should().NotBeNull();
        user1!.Should().OnlyContain(t => t.UserId == "user-001");
    }

    public record TaskDto(int Id, string UserId, string Title, string Status, DateTime CreatedAt, DateTime UpdatedAt);
}
