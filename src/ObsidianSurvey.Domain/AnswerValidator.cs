using System.Text.RegularExpressions;

namespace ObsidianSurvey.Domain;

public sealed record AnswerIssue(Guid QuestionId, string Code, string Message);

public static class AnswerValidator
{
    public static IReadOnlyList<AnswerIssue> Validate(SurveyDefinition definition, AnswerSet answers)
    {
        var issues = new List<AnswerIssue>();
        var byQuestion = answers.Answers.ToDictionary(a => a.QuestionId);

        foreach (var answer in answers.Answers)
            if (definition.Questions.All(q => q.Id != answer.QuestionId))
                issues.Add(new(answer.QuestionId, "unknown_question", "Answer references a question not in this survey."));

        foreach (var question in definition.Questions)
        {
            if (!byQuestion.TryGetValue(question.Id, out var answer))
            {
                if (question.Required)
                    issues.Add(new(question.Id, "required", $"\"{question.Text}\" requires an answer."));
                continue;
            }

            switch (question.Type)
            {
                case QuestionType.SingleChoice or QuestionType.MultiChoice or QuestionType.Scale:
                    if (answer.ChoiceIds is not { Count: > 0 })
                    { issues.Add(new(question.Id, "wrong_answer_kind", "Expected one or more choice selections.")); break; }
                    if (question.Type != QuestionType.MultiChoice && answer.ChoiceIds.Count > 1)
                        issues.Add(new(question.Id, "too_many_choices", "This question accepts a single selection."));
                    foreach (var choiceId in answer.ChoiceIds)
                        if (question.Choices.All(c => c.Id != choiceId))
                            issues.Add(new(question.Id, "unknown_choice", "Selected choice is not part of this question."));
                    break;

                case QuestionType.Number:
                    if (answer.NumberValue is not { } value)
                    { issues.Add(new(question.Id, "wrong_answer_kind", "Expected a number.")); break; }
                    if (value < question.Number?.Min || value > question.Number?.Max)
                        issues.Add(new(question.Id, "number_out_of_bounds",
                            $"Value must be between {question.Number?.Min} and {question.Number?.Max}."));
                    break;

                case QuestionType.TextRegex:
                    if (answer.Text is not { } text)
                    { issues.Add(new(question.Id, "wrong_answer_kind", "Expected text.")); break; }
                    if (question.TextValidation is { } spec &&
                        !Regex.IsMatch(text, spec.RegexPattern, RegexOptions.None, TimeSpan.FromMilliseconds(200)))
                        issues.Add(new(question.Id, "regex_mismatch", "Text does not match the required format."));
                    break;
            }
        }

        return issues;
    }
}
