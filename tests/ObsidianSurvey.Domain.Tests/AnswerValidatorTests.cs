using ObsidianSurvey.Domain;

namespace ObsidianSurvey.Domain.Tests;

public class AnswerValidatorTests
{
    private static readonly SurveyDefinition Def = TestDefinitions.WorkStyle();

    private static AnswerSet Answers(params Answer[] answers) => new(answers);

    [Fact]
    public void Valid_full_answer_set_has_no_issues()
    {
        var set = Answers(
            new Answer(TestDefinitions.Q1, [TestDefinitions.Q1ChoiceA], null, null),
            new Answer(TestDefinitions.Q2, null, 7, null));
        Assert.Empty(AnswerValidator.Validate(Def, set));
    }

    [Fact]
    public void Missing_required_question_is_reported()
    {
        var set = Answers(new Answer(TestDefinitions.Q2, null, 7, null)); // Q1 required, absent
        var issue = Assert.Single(AnswerValidator.Validate(Def, set));
        Assert.Equal("required", issue.Code);
        Assert.Equal(TestDefinitions.Q1, issue.QuestionId);
    }

    [Fact]
    public void Omitted_optional_question_is_fine()
    {
        var set = Answers(new Answer(TestDefinitions.Q1, [TestDefinitions.Q1ChoiceB], null, null));
        Assert.Empty(AnswerValidator.Validate(Def, set));
    }

    [Fact]
    public void Unknown_choice_id_is_reported()
    {
        var set = Answers(
            new Answer(TestDefinitions.Q1, [Guid.NewGuid()], null, null),
            new Answer(TestDefinitions.Q2, null, 7, null));
        var issue = Assert.Single(AnswerValidator.Validate(Def, set));
        Assert.Equal("unknown_choice", issue.Code);
    }

    [Fact]
    public void Single_choice_rejects_multiple_selections()
    {
        var set = Answers(
            new Answer(TestDefinitions.Q1, [TestDefinitions.Q1ChoiceA, TestDefinitions.Q1ChoiceB], null, null),
            new Answer(TestDefinitions.Q2, null, 7, null));
        var issue = Assert.Single(AnswerValidator.Validate(Def, set));
        Assert.Equal("too_many_choices", issue.Code);
    }

    [Fact]
    public void Number_outside_min_max_is_reported()
    {
        var set = Answers(
            new Answer(TestDefinitions.Q1, [TestDefinitions.Q1ChoiceA], null, null),
            new Answer(TestDefinitions.Q2, null, 11, null)); // max is 10
        var issue = Assert.Single(AnswerValidator.Validate(Def, set));
        Assert.Equal("number_out_of_bounds", issue.Code);
    }

    [Fact]
    public void Answer_to_unknown_question_is_reported()
    {
        var set = Answers(
            new Answer(TestDefinitions.Q1, [TestDefinitions.Q1ChoiceA], null, null),
            new Answer(Guid.NewGuid(), null, 1, null));
        var issue = Assert.Single(AnswerValidator.Validate(Def, set));
        Assert.Equal("unknown_question", issue.Code);
    }

    [Fact]
    public void Regex_question_validates_pattern()
    {
        var qId = Guid.NewGuid();
        var def = TestDefinitions.WorkStyle() with
        {
            Questions =
            [
                new Question(qId, "Employee id (3 digits)", QuestionType.TextRegex, Required: true,
                    Choices: [], Number: null, TextValidation: new TextSpec(@"^\d{3}$")),
            ],
        };
        var bad = AnswerValidator.Validate(def, new AnswerSet([new Answer(qId, null, null, "12x")]));
        Assert.Equal("regex_mismatch", Assert.Single(bad).Code);
        var good = AnswerValidator.Validate(def, new AnswerSet([new Answer(qId, null, null, "123")]));
        Assert.Empty(good);
    }

    [Fact]
    public void Wrong_answer_kind_for_question_type_is_reported()
    {
        var set = Answers(
            new Answer(TestDefinitions.Q1, null, 3, null), // number given to a choice question
            new Answer(TestDefinitions.Q2, null, 7, null));
        var issue = Assert.Single(AnswerValidator.Validate(Def, set));
        Assert.Equal("wrong_answer_kind", issue.Code);
    }
}
