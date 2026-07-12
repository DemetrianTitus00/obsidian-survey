using System.Text.Json;
using ObsidianSurvey.Domain;

namespace ObsidianSurvey.Domain.Tests;

public class SerializationTests
{
    [Fact]
    public void Definition_round_trips_through_json()
    {
        var definition = TestDefinitions.WorkStyle();
        var json = JsonSerializer.Serialize(definition);
        var back = JsonSerializer.Deserialize<SurveyDefinition>(json);

        Assert.NotNull(back);
        Assert.Equal(definition.SchemaVersion, back!.SchemaVersion);
        Assert.Equal(definition.Questions.Count, back.Questions.Count);
        Assert.Equal(definition.Questions[0].Choices[0].Contributions[0].Points,
                     back.Questions[0].Choices[0].Contributions[0].Points);
        Assert.Equal(definition.ProfileMappings[0].Ranges[0].Label,
                     back.ProfileMappings[0].Ranges[0].Label);
    }

    [Fact]
    public void SchemaVersion_is_present_in_json()
    {
        var json = JsonSerializer.Serialize(TestDefinitions.WorkStyle());
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(1, doc.RootElement.GetProperty("SchemaVersion").GetInt32());
    }
}
