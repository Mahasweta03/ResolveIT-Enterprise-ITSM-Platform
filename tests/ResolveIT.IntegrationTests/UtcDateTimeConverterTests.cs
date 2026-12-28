using System.Text.Json;
using ResolveIT.Api;

namespace ResolveIT.IntegrationTests;

public sealed class UtcDateTimeConverterTests
{
    private static readonly JsonSerializerOptions Options = new() { Converters = { new UtcDateTimeConverter() } };

    [Fact]
    public void Times_read_from_sql_server_are_sent_as_utc()
    {
        var stored = new DateTime(2026, 12, 26, 10, 6, 28, DateTimeKind.Unspecified);
        Assert.Equal("\"2026-12-26T10:06:28Z\"", JsonSerializer.Serialize(stored, Options));
        Assert.Equal("\"2026-12-26T10:06:28Z\"", JsonSerializer.Serialize<DateTime?>(stored, Options));
        Assert.Equal("null", JsonSerializer.Serialize<DateTime?>(null, Options));
    }

    [Theory]
    [InlineData("\"2026-12-26T10:00:00Z\"")]
    [InlineData("\"2026-12-26T10:00:00\"")]
    [InlineData("\"2026-12-26T15:30:00+05:30\"")]
    public void Received_times_are_converted_to_utc(string json)
    {
        var value = JsonSerializer.Deserialize<DateTime>(json, Options);
        Assert.Equal((new DateTime(2026, 12, 26, 10, 0, 0), DateTimeKind.Utc), (value, value.Kind));
    }
}
