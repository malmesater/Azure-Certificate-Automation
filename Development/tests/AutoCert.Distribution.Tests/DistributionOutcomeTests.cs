using System.Text.Json;

using Xunit;

namespace AutoCert.Distribution.Tests;

/// <summary>
/// Guards against a regression where <see cref="DistributionOutcome"/> serialized as a raw
/// number (0/1/2) instead of its name over the API — the type-level
/// <c>[JsonConverter(typeof(JsonStringEnumConverter))]</c> attribute must produce string output
/// even with a completely default <see cref="JsonSerializerOptions"/> (no converters registered),
/// since that's exactly the scenario that broke: a global options registration that turned out
/// not to be the instance actually used to serialize HTTP responses.
/// </summary>
public sealed class DistributionOutcomeTests
{
    [Theory]
    [InlineData(DistributionOutcome.Succeeded, "\"Succeeded\"")]
    [InlineData(DistributionOutcome.Skipped, "\"Skipped\"")]
    [InlineData(DistributionOutcome.Failed, "\"Failed\"")]
    [InlineData(DistributionOutcome.Running, "\"Running\"")]
    public void SerializesAsItsName_WithDefaultOptions_NoGlobalConverterRegistered(DistributionOutcome outcome, string expectedJson)
    {
        var json = JsonSerializer.Serialize(outcome, new JsonSerializerOptions());

        Assert.Equal(expectedJson, json);
    }

    [Fact]
    public void NullableOutcome_OnDistributionTarget_SerializesAsStringNotNumber()
    {
        var target = new DistributionTarget
        {
            Id = "id-1",
            CertificateName = "example-com",
            TargetType = WellKnownTargetTypes.AzureAppService,
            LastOutcome = DistributionOutcome.Failed
        };

        var json = JsonSerializer.Serialize(target, new JsonSerializerOptions());

        Assert.Contains("\"LastOutcome\":\"Failed\"", json);
        Assert.DoesNotContain("\"LastOutcome\":2", json);
    }
}
