using ObsidianSurvey.Domain;

namespace ObsidianSurvey.Domain.Tests;

public static class TestDefinitions
{
    public static readonly Guid Autonomy = new("11111111-1111-1111-1111-111111111111");
    public static readonly Guid Rigor = new("22222222-2222-2222-2222-222222222222");
    public static readonly Guid Q1 = new("aaaaaaaa-0000-0000-0000-000000000001");
    public static readonly Guid Q1ChoiceA = new("aaaaaaaa-0000-0000-0000-00000000000a");
    public static readonly Guid Q1ChoiceB = new("aaaaaaaa-0000-0000-0000-00000000000b");
    public static readonly Guid Q2 = new("aaaaaaaa-0000-0000-0000-000000000002");
    public static readonly Guid Q2Range = new("aaaaaaaa-0000-0000-0000-0000000000f1");

    /// <summary>Two dimensions, one single-choice question (0-3 pts Autonomy / 2 pts Rigor),
    /// one optional number question (1-10; 6-10 gives Rigor +3). Label ranges cover all
    /// achievable totals: Autonomy 0-3, Rigor 0-5.</summary>
    public static SurveyDefinition WorkStyle() => new(
        SchemaVersion: 1,
        Title: "Work style",
        Questions:
        [
            new Question(Q1, "How do you plan your week?", QuestionType.SingleChoice, Required: true,
                Choices:
                [
                    new Choice(Q1ChoiceA, "I set my own agenda", [new ScoreContribution(Autonomy, 3)]),
                    new Choice(Q1ChoiceB, "I follow the process doc", [new ScoreContribution(Rigor, 2)]),
                ],
                Number: null, TextValidation: null),
            new Question(Q2, "Hours of deep work per week?", QuestionType.Number, Required: false,
                Choices: [],
                Number: new NumberSpec(Min: 1, Max: 10,
                    Ranges: [new NumberRange(Q2Range, From: 6, To: 10, [new ScoreContribution(Rigor, 3)])]),
                TextValidation: null),
        ],
        Dimensions:
        [
            new Dimension(Autonomy, "Autonomy"),
            new Dimension(Rigor, "Rigor"),
        ],
        ProfileMappings:
        [
            new ProfileMapping(Autonomy,
                [new LabelRange(Guid.NewGuid(), 0, 1, "Guided"), new LabelRange(Guid.NewGuid(), 2, 3, "Independent")]),
            new ProfileMapping(Rigor,
                [new LabelRange(Guid.NewGuid(), 0, 2, "Flexible"), new LabelRange(Guid.NewGuid(), 3, 5, "Structured")]),
        ]);
}
