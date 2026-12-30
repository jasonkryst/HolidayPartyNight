using System.Net;
using NorthPole.Api.Startup;

namespace NorthPole.Core.Tests.Startup;

/// <summary>The container health check that replaces the shell one (#198: the chiseled image has no shell).</summary>
public class HealthCheckCommandTests
{
    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public Uri? Asked { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked = request.RequestUri;
            return Task.FromResult(answer(request));
        }
    }

    private static Fake Answer(HttpStatusCode code, string body) =>
        new(_ => new HttpResponseMessage(code) { Content = new StringContent(body) });

    [Theory]
    [InlineData(null, 8080)]
    [InlineData("", 8080)]
    [InlineData("8080", 8080)]
    [InlineData("5000", 5000)]
    [InlineData("8081;8082", 8081)]
    [InlineData(" 9000 , 9001", 9000)]
    [InlineData("abc", 8080)]
    [InlineData("0", 8080)]
    [InlineData("70000", 8080)]
    [InlineData("-1", 8080)]
    [InlineData("+80", 8080)]
    public void The_port_comes_from_ASPNETCORE_HTTP_PORTS_or_defaults_to_8080(string? ports, int expected) =>
        Assert.Equal(expected, HealthCheckCommand.PortFrom(ports));

    [Theory]
    [InlineData(200, """{"status":"ok","version":"1.2.3"}""", true)]
    [InlineData(200, """{"status":"down"}""", false)]
    [InlineData(200, """{"status":1}""", false)]
    [InlineData(200, """["ok"]""", false)]
    [InlineData(200, "ok", false)]
    [InlineData(200, "", false)]
    [InlineData(503, """{"status":"ok"}""", false)]
    [InlineData(302, """{"status":"ok"}""", false)]
    public void Healthy_means_200_and_status_ok(int code, string body, bool healthy) =>
        Assert.Equal(healthy, HealthCheckCommand.IsHealthy(code, body));

    [Fact]
    public async Task A_healthy_app_exits_0_and_only_its_own_loopback_port_is_called()
    {
        var fake = Answer(HttpStatusCode.OK, """{"status":"ok"}""");
        Assert.Equal(0, await HealthCheckCommand.RunAsync(8123, fake));
        Assert.Equal(new Uri("http://127.0.0.1:8123/api/health"), fake.Asked);
    }

    [Fact]
    public async Task A_failing_app_exits_1() =>
        Assert.Equal(1, await HealthCheckCommand.RunAsync(8080, Answer(HttpStatusCode.InternalServerError, "boom")));

    [Fact]
    public async Task Nothing_listening_exits_1() =>
        Assert.Equal(1, await HealthCheckCommand.RunAsync(8080, new Fake(_ => throw new HttpRequestException("refused"))));

    [Fact]
    public async Task A_timeout_exits_1() =>
        Assert.Equal(1, await HealthCheckCommand.RunAsync(8080, new Fake(_ => throw new TaskCanceledException())));

    [Theory]
    [InlineData(null, "UTC")]
    [InlineData("", "UTC")]
    [InlineData("UTC", "UTC")]
    [InlineData("Etc/UTC", "Etc/UTC")]
    [InlineData("America/Chicago", "America/Chicago")]
    public void No_warning_when_the_time_zone_loaded(string? tz, string local) =>
        Assert.Null(HealthCheckCommand.TimeZoneProblem(tz, local));

    [Fact]
    public void A_warning_when_TZ_is_set_but_the_server_fell_back_to_UTC()
    {
        var warning = HealthCheckCommand.TimeZoneProblem("America/Chicago", "UTC");
        Assert.NotNull(warning);
        Assert.Contains("America/Chicago", warning);
    }

    [Fact]
    public void A_strange_TZ_value_is_never_echoed_into_the_log()
    {
        var warning = HealthCheckCommand.TimeZoneProblem("Bad\nFAKE LOG LINE", "UTC");
        Assert.NotNull(warning);
        Assert.DoesNotContain("FAKE", warning);
        Assert.DoesNotContain("\n", warning);
    }
}
