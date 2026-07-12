namespace ObsidianSurvey.Domain;

public enum QuestionType { SingleChoice, MultiChoice, Scale, Number, TextRegex }

public sealed record ScoreContribution(Guid DimensionId, int Points);

public sealed record Choice(Guid Id, string Text, IReadOnlyList<ScoreContribution> Contributions);

/// <summary>Inclusive on both ends. A number answer inside [From, To] adds this range's contributions.</summary>
public sealed record NumberRange(Guid Id, decimal From, decimal To, IReadOnlyList<ScoreContribution> Contributions);

public sealed record NumberSpec(decimal? Min, decimal? Max, IReadOnlyList<NumberRange> Ranges);

public sealed record TextSpec(string RegexPattern);

/// <summary>Choices apply to SingleChoice/MultiChoice/Scale; Number to Number; TextValidation to TextRegex.</summary>
public sealed record Question(
    Guid Id,
    string Text,
    QuestionType Type,
    bool Required,
    IReadOnlyList<Choice> Choices,
    NumberSpec? Number,
    TextSpec? TextValidation);

public sealed record Dimension(Guid Id, string Name);

/// <summary>Inclusive on both ends. A dimension total inside [From, To] gets this label.</summary>
public sealed record LabelRange(Guid Id, int From, int To, string Label);

public sealed record ProfileMapping(Guid DimensionId, IReadOnlyList<LabelRange> Ranges);

/// <summary>The immutable versioned survey document stored as JSONB in a SurveyVersion row.
/// SchemaVersion discriminates document shape; bump it on any shape change and keep old readers.</summary>
public sealed record SurveyDefinition(
    int SchemaVersion,
    string Title,
    IReadOnlyList<Question> Questions,
    IReadOnlyList<Dimension> Dimensions,
    IReadOnlyList<ProfileMapping> ProfileMappings);
