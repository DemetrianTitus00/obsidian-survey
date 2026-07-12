namespace ObsidianSurvey.Domain;

/// <summary>Exactly one of ChoiceIds / NumberValue / Text is set, matching the question's type.</summary>
public sealed record Answer(Guid QuestionId, IReadOnlyList<Guid>? ChoiceIds, decimal? NumberValue, string? Text);

public sealed record AnswerSet(IReadOnlyList<Answer> Answers);
