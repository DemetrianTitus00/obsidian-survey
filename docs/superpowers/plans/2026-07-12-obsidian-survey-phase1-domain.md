# Obsidian Survey — Phase 1: Domain & Scoring Engine Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build the pure domain core of obsidian-survey: the versioned survey-definition document model, answer validation, the scoring engine, and the publish-blocking definition validators — fully unit- and property-tested, with zero infrastructure dependencies.

**Architecture:** `ObsidianSurvey.Domain` is a dependency-free class library holding immutable record types for survey definitions (with `SchemaVersion` discriminator and stable GUIDs on every sub-entity), a pure `ScoringEngine.Score(definition, answers)` function, an `AnswerValidator` for respondent input, and a `DefinitionValidator` whose issues are publish blockers. Phase 2 (persistence/API), 3 (UI), and 4 (reports/ops) build on these exact types.

**Tech Stack:** .NET 10, C#, xUnit, FsCheck.Xunit (property-based tests), System.Text.Json.

**Spec:** `docs/superpowers/specs/2026-07-12-obsidian-survey-design.md`. This plan covers the spec's "Scoring engine" section, the document shape inside "SurveyVersion", answer validation rules, and publish-blocker validation. Persistence, API, UI, reports, GDPR, and ops are Phases 2–4 (separate plans).

## Global Constraints

- Target framework: `net10.0` for all projects.
- `ObsidianSurvey.Domain` must have **no package references and no project references** (pure BCL). Property enforced by Phase 2's architecture tests; keep it true from day one.
- Every referenceable sub-entity in a definition (question, choice, number range, dimension, label range) carries a stable `Guid Id`. Dimension references are **by GUID, never by name**.
- `SurveyDefinition.SchemaVersion` is `1` for everything in this plan.
- Combination rule (verbatim from spec): a dimension's score is the **sum** of all contributing points across all answered questions; every selected choice in a multi-choice question contributes independently; number answers contribute the points of the range they fall in; unanswered optional questions contribute zero. No caps, no precedence.
- All label and number ranges are **inclusive on both ends**.
- Commit after every task (green tests), message style: `feat(domain): ...` / `test(domain): ...`.
- Run tests with `dotnet test` from the repo root; all tasks end green.

---

### Task 1: Solution scaffold

**Files:**
- Create: `ObsidianSurvey.sln`
- Create: `src/ObsidianSurvey.Domain/ObsidianSurvey.Domain.csproj`
- Create: `tests/ObsidianSurvey.Domain.Tests/ObsidianSurvey.Domain.Tests.csproj`
- Create: `.gitignore`, `Directory.Build.props`

**Interfaces:**
- Consumes: nothing (first task).
- Produces: buildable solution; namespace root `ObsidianSurvey.Domain`; test project referencing the domain project with xUnit + FsCheck.Xunit installed.

- [x] **Step 1: Scaffold solution and projects**

Run from `C:\Acensi\obsidian-survey`:

```powershell
dotnet new gitignore
dotnet new sln -n ObsidianSurvey
dotnet new classlib -n ObsidianSurvey.Domain -o src/ObsidianSurvey.Domain -f net10.0
dotnet new xunit -n ObsidianSurvey.Domain.Tests -o tests/ObsidianSurvey.Domain.Tests -f net10.0
dotnet sln add src/ObsidianSurvey.Domain tests/ObsidianSurvey.Domain.Tests
dotnet add tests/ObsidianSurvey.Domain.Tests reference src/ObsidianSurvey.Domain
dotnet add tests/ObsidianSurvey.Domain.Tests package FsCheck.Xunit
```

Delete the template files `src/ObsidianSurvey.Domain/Class1.cs` and `tests/ObsidianSurvey.Domain.Tests/UnitTest1.cs`.

- [x] **Step 2: Add Directory.Build.props**

Create `Directory.Build.props` at repo root:

```xml
<Project>
  <PropertyGroup>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <LangVersion>latest</LangVersion>
  </PropertyGroup>
</Project>
```

- [x] **Step 3: Verify build and test run**

Run: `dotnet test`
Expected: build succeeds; `0 tests` or template-free pass (no failures).

- [x] **Step 4: Commit**

```powershell
git add -A
git commit -m "feat: scaffold solution with Domain project and test project"
```

---

### Task 2: Survey definition document model

**Files:**
- Create: `src/ObsidianSurvey.Domain/SurveyDefinition.cs`
- Create: `tests/ObsidianSurvey.Domain.Tests/SerializationTests.cs`
- Create: `tests/ObsidianSurvey.Domain.Tests/TestDefinitions.cs`

**Interfaces:**
- Consumes: nothing.
- Produces (all later tasks and Phase 2 depend on these exact types):
  - `enum QuestionType { SingleChoice, MultiChoice, Scale, Number, TextRegex }`
  - `record ScoreContribution(Guid DimensionId, int Points)`
  - `record Choice(Guid Id, string Text, IReadOnlyList<ScoreContribution> Contributions)`
  - `record NumberRange(Guid Id, decimal From, decimal To, IReadOnlyList<ScoreContribution> Contributions)`
  - `record NumberSpec(decimal? Min, decimal? Max, IReadOnlyList<NumberRange> Ranges)`
  - `record TextSpec(string RegexPattern)`
  - `record Question(Guid Id, string Text, QuestionType Type, bool Required, IReadOnlyList<Choice> Choices, NumberSpec? Number, TextSpec? TextValidation)`
  - `record Dimension(Guid Id, string Name)`
  - `record LabelRange(Guid Id, int From, int To, string Label)`
  - `record ProfileMapping(Guid DimensionId, IReadOnlyList<LabelRange> Ranges)`
  - `record SurveyDefinition(int SchemaVersion, string Title, IReadOnlyList<Question> Questions, IReadOnlyList<Dimension> Dimensions, IReadOnlyList<ProfileMapping> ProfileMappings)`
  - Test helper `TestDefinitions.WorkStyle()` returning a small valid definition.

- [x] **Step 1: Write the failing serialization round-trip test**

`tests/ObsidianSurvey.Domain.Tests/SerializationTests.cs`:

```csharp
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
```

`tests/ObsidianSurvey.Domain.Tests/TestDefinitions.cs`:

```csharp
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
```

- [x] **Step 2: Run test to verify it fails**

Run: `dotnet test --filter SerializationTests`
Expected: compile FAILURE — `SurveyDefinition` and related types do not exist.

- [x] **Step 3: Implement the document model**

`src/ObsidianSurvey.Domain/SurveyDefinition.cs`:

```csharp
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
```

- [x] **Step 4: Run tests to verify they pass**

Run: `dotnet test --filter SerializationTests`
Expected: 2 PASS.

- [x] **Step 5: Commit**

```powershell
git add -A
git commit -m "feat(domain): survey definition document model with schema version and stable ids"
```

---

### Task 3: Answer model and answer validation

**Files:**
- Create: `src/ObsidianSurvey.Domain/Answers.cs`
- Create: `src/ObsidianSurvey.Domain/AnswerValidator.cs`
- Test: `tests/ObsidianSurvey.Domain.Tests/AnswerValidatorTests.cs`

**Interfaces:**
- Consumes: Task 2 types.
- Produces:
  - `record Answer(Guid QuestionId, IReadOnlyList<Guid>? ChoiceIds, decimal? NumberValue, string? Text)`
  - `record AnswerSet(IReadOnlyList<Answer> Answers)`
  - `record AnswerIssue(Guid QuestionId, string Code, string Message)` — codes: `required`, `unknown_question`, `unknown_choice`, `too_many_choices`, `number_out_of_bounds`, `regex_mismatch`, `wrong_answer_kind`
  - `static IReadOnlyList<AnswerIssue> AnswerValidator.Validate(SurveyDefinition definition, AnswerSet answers)` — empty list means valid; scoring requires a valid set.

- [x] **Step 1: Write the failing tests**

`tests/ObsidianSurvey.Domain.Tests/AnswerValidatorTests.cs`:

```csharp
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
        var dim = TestDefinitions.Autonomy;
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
```

- [x] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter AnswerValidatorTests`
Expected: compile FAILURE — `Answer`, `AnswerSet`, `AnswerValidator` do not exist.

- [x] **Step 3: Implement**

`src/ObsidianSurvey.Domain/Answers.cs`:

```csharp
namespace ObsidianSurvey.Domain;

/// <summary>Exactly one of ChoiceIds / NumberValue / Text is set, matching the question's type.</summary>
public sealed record Answer(Guid QuestionId, IReadOnlyList<Guid>? ChoiceIds, decimal? NumberValue, string? Text);

public sealed record AnswerSet(IReadOnlyList<Answer> Answers);
```

`src/ObsidianSurvey.Domain/AnswerValidator.cs`:

```csharp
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
```

Note the 200 ms regex timeout: patterns are author-supplied, text is respondent-supplied — the timeout bounds catastrophic-backtracking (ReDoS) input.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test --filter AnswerValidatorTests`
Expected: 9 PASS.

- [ ] **Step 5: Commit**

```powershell
git add -A
git commit -m "feat(domain): answer model and respondent answer validation"
```

---

### Task 4: Scoring engine — choice questions and summation

**Files:**
- Create: `src/ObsidianSurvey.Domain/ScoringEngine.cs`
- Test: `tests/ObsidianSurvey.Domain.Tests/ScoringEngineTests.cs`

**Interfaces:**
- Consumes: Tasks 2–3 types.
- Produces:
  - `record ScoreResult(IReadOnlyDictionary<Guid, int> DimensionScores, IReadOnlyDictionary<Guid, string> ProfileLabels)`
  - `class ScoringException : Exception`
  - `static ScoreResult ScoringEngine.Score(SurveyDefinition definition, AnswerSet answers)` — caller must have validated answers first; throws `ScoringException` if a total maps to no label. Label mapping is implemented in this task; Task 5 only pins number-question semantics with additional tests.

- [ ] **Step 1: Write the failing tests**

`tests/ObsidianSurvey.Domain.Tests/ScoringEngineTests.cs`:

```csharp
using ObsidianSurvey.Domain;

namespace ObsidianSurvey.Domain.Tests;

public class ScoringEngineTests
{
    private static readonly SurveyDefinition Def = TestDefinitions.WorkStyle();

    [Fact]
    public void Single_choice_contributes_selected_choice_points()
    {
        var result = ScoringEngine.Score(Def, new AnswerSet(
            [new Answer(TestDefinitions.Q1, [TestDefinitions.Q1ChoiceA], null, null)]));

        Assert.Equal(3, result.DimensionScores[TestDefinitions.Autonomy]);
        Assert.Equal(0, result.DimensionScores[TestDefinitions.Rigor]);
    }

    [Fact]
    public void Every_dimension_gets_a_score_even_at_zero()
    {
        var result = ScoringEngine.Score(Def, new AnswerSet(
            [new Answer(TestDefinitions.Q1, [TestDefinitions.Q1ChoiceA], null, null)]));

        Assert.Equal(2, result.DimensionScores.Count);
    }

    [Fact]
    public void Multi_choice_sums_each_selected_choice_independently()
    {
        var dim = TestDefinitions.Autonomy;
        var qId = Guid.NewGuid();
        var c1 = Guid.NewGuid(); var c2 = Guid.NewGuid();
        var def = Def with
        {
            Questions =
            [
                new Question(qId, "Pick all that apply", QuestionType.MultiChoice, Required: true,
                    Choices:
                    [
                        new Choice(c1, "First", [new ScoreContribution(dim, 2)]),
                        new Choice(c2, "Second", [new ScoreContribution(dim, 5)]),
                    ],
                    Number: null, TextValidation: null),
            ],
            ProfileMappings =
            [
                new ProfileMapping(dim, [new LabelRange(Guid.NewGuid(), 0, 10, "Any")]),
                new ProfileMapping(TestDefinitions.Rigor, [new LabelRange(Guid.NewGuid(), 0, 0, "None")]),
            ],
        };

        var result = ScoringEngine.Score(def, new AnswerSet([new Answer(qId, [c1, c2], null, null)]));
        Assert.Equal(7, result.DimensionScores[dim]);
    }

    [Fact]
    public void Choice_contributing_to_multiple_dimensions_scores_each()
    {
        var qId = Guid.NewGuid(); var c1 = Guid.NewGuid();
        var def = Def with
        {
            Questions =
            [
                new Question(qId, "One choice, two dimensions", QuestionType.SingleChoice, Required: true,
                    Choices: [new Choice(c1, "Both", [
                        new ScoreContribution(TestDefinitions.Autonomy, 1),
                        new ScoreContribution(TestDefinitions.Rigor, 4)])],
                    Number: null, TextValidation: null),
            ],
            ProfileMappings =
            [
                new ProfileMapping(TestDefinitions.Autonomy, [new LabelRange(Guid.NewGuid(), 0, 5, "Any")]),
                new ProfileMapping(TestDefinitions.Rigor, [new LabelRange(Guid.NewGuid(), 0, 5, "Any")]),
            ],
        };

        var result = ScoringEngine.Score(def, new AnswerSet([new Answer(qId, [c1], null, null)]));
        Assert.Equal(1, result.DimensionScores[TestDefinitions.Autonomy]);
        Assert.Equal(4, result.DimensionScores[TestDefinitions.Rigor]);
    }

    [Fact]
    public void Profile_labels_come_from_the_range_containing_the_total()
    {
        var result = ScoringEngine.Score(Def, new AnswerSet(
            [new Answer(TestDefinitions.Q1, [TestDefinitions.Q1ChoiceA], null, null)]));

        Assert.Equal("Independent", result.ProfileLabels[TestDefinitions.Autonomy]); // 3 in [2,3]
        Assert.Equal("Flexible", result.ProfileLabels[TestDefinitions.Rigor]);       // 0 in [0,2]
    }

    [Fact]
    public void Total_outside_every_label_range_throws_loudly()
    {
        var def = Def with
        {
            ProfileMappings =
            [
                new ProfileMapping(TestDefinitions.Autonomy, [new LabelRange(Guid.NewGuid(), 0, 1, "OnlyLow")]),
                new ProfileMapping(TestDefinitions.Rigor, [new LabelRange(Guid.NewGuid(), 0, 5, "Any")]),
            ],
        };

        Assert.Throws<ScoringException>(() => ScoringEngine.Score(def, new AnswerSet(
            [new Answer(TestDefinitions.Q1, [TestDefinitions.Q1ChoiceA], null, null)]))); // Autonomy total 3
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter ScoringEngineTests`
Expected: compile FAILURE — `ScoringEngine`, `ScoreResult`, `ScoringException` do not exist.

- [ ] **Step 3: Implement**

`src/ObsidianSurvey.Domain/ScoringEngine.cs`:

```csharp
namespace ObsidianSurvey.Domain;

public sealed record ScoreResult(
    IReadOnlyDictionary<Guid, int> DimensionScores,
    IReadOnlyDictionary<Guid, string> ProfileLabels);

/// <summary>A computed dimension total fell outside every label range. Publish validation
/// prevents this for validated definitions; reaching it means a definition bypassed validation.</summary>
public sealed class ScoringException(string message) : Exception(message);

public static class ScoringEngine
{
    /// <summary>Pure. Caller must have run AnswerValidator first. A dimension's score is the
    /// sum of all contributing points across all answered questions; unanswered questions
    /// contribute zero; every dimension appears in the result, at zero if untouched.</summary>
    public static ScoreResult Score(SurveyDefinition definition, AnswerSet answers)
    {
        var totals = definition.Dimensions.ToDictionary(d => d.Id, _ => 0);
        var questions = definition.Questions.ToDictionary(q => q.Id);

        foreach (var answer in answers.Answers)
        {
            if (!questions.TryGetValue(answer.QuestionId, out var question)) continue;

            switch (question.Type)
            {
                case QuestionType.SingleChoice or QuestionType.MultiChoice or QuestionType.Scale:
                    foreach (var choiceId in answer.ChoiceIds ?? [])
                        foreach (var c in question.Choices.FirstOrDefault(ch => ch.Id == choiceId)?.Contributions ?? [])
                            totals[c.DimensionId] += c.Points;
                    break;

                case QuestionType.Number when answer.NumberValue is { } value:
                    foreach (var range in question.Number?.Ranges ?? [])
                        if (value >= range.From && value <= range.To)
                            foreach (var c in range.Contributions)
                                totals[c.DimensionId] += c.Points;
                    break;
                // TextRegex answers are unscored in schema version 1.
            }
        }

        var labels = new Dictionary<Guid, string>();
        foreach (var mapping in definition.ProfileMappings)
        {
            var total = totals[mapping.DimensionId];
            var range = mapping.Ranges.FirstOrDefault(r => total >= r.From && total <= r.To)
                ?? throw new ScoringException(
                    $"Dimension {mapping.DimensionId} total {total} maps to no label range.");
            labels[mapping.DimensionId] = range.Label;
        }

        return new ScoreResult(totals, labels);
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test --filter ScoringEngineTests`
Expected: 6 PASS. (Number-question scoring is exercised further in Task 5.)

- [ ] **Step 5: Commit**

```powershell
git add -A
git commit -m "feat(domain): scoring engine with sum combination rule and label mapping"
```

---

### Task 5: Scoring engine — number questions and unanswered behavior

**Files:**
- Modify: `tests/ObsidianSurvey.Domain.Tests/ScoringEngineTests.cs` (append tests)

**Interfaces:**
- Consumes: Task 4 `ScoringEngine` (implementation already handles numbers; this task pins the behavior with tests and fixes anything the tests expose).
- Produces: verified number-range semantics (inclusive bounds, outside-all-ranges contributes zero, unanswered optional contributes zero).

- [ ] **Step 1: Append the tests**

Append to `ScoringEngineTests.cs`:

```csharp
    [Fact]
    public void Number_in_range_contributes_range_points_bounds_inclusive()
    {
        foreach (var (value, expected) in new (decimal, int)[] { (5, 0), (6, 3), (10, 3) })
        {
            var result = ScoringEngine.Score(Def, new AnswerSet(
            [
                new Answer(TestDefinitions.Q1, [TestDefinitions.Q1ChoiceB], null, null),
                new Answer(TestDefinitions.Q2, null, value, null),
            ]));
            Assert.Equal(2 + expected, result.DimensionScores[TestDefinitions.Rigor]);
        }
    }

    [Fact]
    public void Number_outside_all_ranges_contributes_zero()
    {
        var result = ScoringEngine.Score(Def, new AnswerSet(
        [
            new Answer(TestDefinitions.Q1, [TestDefinitions.Q1ChoiceB], null, null),
            new Answer(TestDefinitions.Q2, null, 2, null), // in [1,10] bounds but below range [6,10]
        ]));
        Assert.Equal(2, result.DimensionScores[TestDefinitions.Rigor]);
    }

    [Fact]
    public void Unanswered_optional_question_contributes_zero()
    {
        var withoutQ2 = ScoringEngine.Score(Def, new AnswerSet(
            [new Answer(TestDefinitions.Q1, [TestDefinitions.Q1ChoiceB], null, null)]));
        Assert.Equal(2, withoutQ2.DimensionScores[TestDefinitions.Rigor]);
        Assert.Equal("Flexible", withoutQ2.ProfileLabels[TestDefinitions.Rigor]);
    }
```

- [ ] **Step 2: Run tests**

Run: `dotnet test --filter ScoringEngineTests`
Expected: all PASS (Task 4's implementation already covers these). If any fail, fix `ScoringEngine.Score` — the tests define the contract.

- [ ] **Step 3: Commit**

```powershell
git add -A
git commit -m "test(domain): pin number-range and unanswered-question scoring semantics"
```

---

### Task 6: Definition validator (publish blockers)

**Files:**
- Create: `src/ObsidianSurvey.Domain/DefinitionValidator.cs`
- Test: `tests/ObsidianSurvey.Domain.Tests/DefinitionValidatorTests.cs`

**Interfaces:**
- Consumes: Task 2 types, Task 4 semantics (achievable totals mirror the combination rule).
- Produces:
  - `record DefinitionIssue(string Code, string Message)` — codes: `unknown_dimension`, `duplicate_id`, `unmapped_dimension`, `label_ranges_overlap`, `label_range_gap`, `unreachable_label`, `invalid_regex`, `number_ranges_overlap`, `bad_question_shape`, `no_questions`, `invalid_number_bounds`
  - `static IReadOnlyList<DefinitionIssue> DefinitionValidator.Validate(SurveyDefinition definition)` — **any issue blocks publish** (spec: publish blockers, not warnings).
  - `static (int Min, int Max) DefinitionValidator.AchievableTotals(SurveyDefinition definition, Guid dimensionId)` — used by the gap/unreachable checks and by Phase 3's builder UI hints.

- [ ] **Step 1: Write the failing tests**

`tests/ObsidianSurvey.Domain.Tests/DefinitionValidatorTests.cs`:

```csharp
using ObsidianSurvey.Domain;

namespace ObsidianSurvey.Domain.Tests;

public class DefinitionValidatorTests
{
    [Fact]
    public void Valid_definition_has_no_issues()
    {
        Assert.Empty(DefinitionValidator.Validate(TestDefinitions.WorkStyle()));
    }

    [Fact]
    public void Contribution_to_undefined_dimension_is_reported()
    {
        var def = TestDefinitions.WorkStyle();
        var q = def.Questions[0];
        var rogue = q.Choices[0] with { Contributions = [new ScoreContribution(Guid.NewGuid(), 1)] };
        def = def with { Questions = [q with { Choices = [rogue, q.Choices[1]] }, def.Questions[1]] };

        Assert.Contains(DefinitionValidator.Validate(def), i => i.Code == "unknown_dimension");
    }

    [Fact]
    public void Overlapping_label_ranges_are_reported()
    {
        var def = TestDefinitions.WorkStyle();
        def = def with
        {
            ProfileMappings =
            [
                new ProfileMapping(TestDefinitions.Autonomy,
                    [new LabelRange(Guid.NewGuid(), 0, 2, "A"), new LabelRange(Guid.NewGuid(), 2, 3, "B")]),
                def.ProfileMappings[1],
            ],
        };
        Assert.Contains(DefinitionValidator.Validate(def), i => i.Code == "label_ranges_overlap");
    }

    [Fact]
    public void Gap_in_achievable_totals_is_reported()
    {
        // Autonomy achievable totals are 0..3; mapping only covers 0..1 -> totals 2,3 unmappable.
        var def = TestDefinitions.WorkStyle();
        def = def with
        {
            ProfileMappings =
            [
                new ProfileMapping(TestDefinitions.Autonomy, [new LabelRange(Guid.NewGuid(), 0, 1, "OnlyLow")]),
                def.ProfileMappings[1],
            ],
        };
        Assert.Contains(DefinitionValidator.Validate(def), i => i.Code == "label_range_gap");
    }

    [Fact]
    public void Label_entirely_outside_achievable_totals_is_reported()
    {
        var def = TestDefinitions.WorkStyle();
        def = def with
        {
            ProfileMappings =
            [
                new ProfileMapping(TestDefinitions.Autonomy,
                    [new LabelRange(Guid.NewGuid(), 0, 3, "Fine"), new LabelRange(Guid.NewGuid(), 50, 60, "Impossible")]),
                def.ProfileMappings[1],
            ],
        };
        Assert.Contains(DefinitionValidator.Validate(def), i => i.Code == "unreachable_label");
    }

    [Fact]
    public void Dimension_without_profile_mapping_is_reported()
    {
        var def = TestDefinitions.WorkStyle();
        def = def with { ProfileMappings = [def.ProfileMappings[0]] }; // Rigor unmapped
        Assert.Contains(DefinitionValidator.Validate(def), i => i.Code == "unmapped_dimension");
    }

    [Fact]
    public void Invalid_regex_is_reported()
    {
        var def = TestDefinitions.WorkStyle();
        def = def with
        {
            Questions =
            [
                .. def.Questions,
                new Question(Guid.NewGuid(), "Broken", QuestionType.TextRegex, false, [], null,
                    new TextSpec("(unclosed")),
            ],
        };
        Assert.Contains(DefinitionValidator.Validate(def), i => i.Code == "invalid_regex");
    }

    [Fact]
    public void Duplicate_ids_are_reported()
    {
        var def = TestDefinitions.WorkStyle();
        def = def with { Questions = [def.Questions[0], def.Questions[0]] };
        Assert.Contains(DefinitionValidator.Validate(def), i => i.Code == "duplicate_id");
    }

    [Fact]
    public void Choice_question_without_choices_is_reported()
    {
        var def = TestDefinitions.WorkStyle();
        def = def with
        {
            Questions =
            [
                new Question(Guid.NewGuid(), "Empty", QuestionType.SingleChoice, true, [], null, null),
                def.Questions[1],
            ],
        };
        Assert.Contains(DefinitionValidator.Validate(def), i => i.Code == "bad_question_shape");
    }

    [Fact]
    public void AchievableTotals_reflect_combination_rule()
    {
        // Autonomy: Q1 required single-choice, choices give 3 or 0 -> [0, 3]. Q2 gives none.
        Assert.Equal((0, 3), DefinitionValidator.AchievableTotals(TestDefinitions.WorkStyle(), TestDefinitions.Autonomy));
        // Rigor: Q1 gives 0 or 2; Q2 optional number adds 0 or 3 -> [0, 5].
        Assert.Equal((0, 5), DefinitionValidator.AchievableTotals(TestDefinitions.WorkStyle(), TestDefinitions.Rigor));
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter DefinitionValidatorTests`
Expected: compile FAILURE — `DefinitionValidator`, `DefinitionIssue` do not exist.

- [ ] **Step 3: Implement**

`src/ObsidianSurvey.Domain/DefinitionValidator.cs`:

```csharp
using System.Text.RegularExpressions;

namespace ObsidianSurvey.Domain;

public sealed record DefinitionIssue(string Code, string Message);

/// <summary>Publish blockers: a definition with any issue must not be publishable.</summary>
public static class DefinitionValidator
{
    public static IReadOnlyList<DefinitionIssue> Validate(SurveyDefinition def)
    {
        var issues = new List<DefinitionIssue>();
        var dimensionIds = def.Dimensions.Select(d => d.Id).ToHashSet();

        if (def.Questions.Count == 0)
            issues.Add(new("no_questions", "A survey needs at least one question."));

        // Duplicate ids across every sub-entity.
        var allIds = def.Questions.Select(q => q.Id)
            .Concat(def.Questions.SelectMany(q => q.Choices.Select(c => c.Id)))
            .Concat(def.Questions.SelectMany(q => q.Number?.Ranges.Select(r => r.Id) ?? []))
            .Concat(def.Dimensions.Select(d => d.Id))
            .Concat(def.ProfileMappings.SelectMany(m => m.Ranges.Select(r => r.Id)));
        foreach (var dup in allIds.GroupBy(id => id).Where(g => g.Count() > 1))
            issues.Add(new("duplicate_id", $"Id {dup.Key} is used more than once."));

        // Question shape + contribution targets + per-question specs.
        foreach (var q in def.Questions)
        {
            var isChoiceType = q.Type is QuestionType.SingleChoice or QuestionType.MultiChoice or QuestionType.Scale;
            if (isChoiceType && q.Choices.Count == 0)
                issues.Add(new("bad_question_shape", $"\"{q.Text}\": choice questions need at least one choice."));
            if (q.Type == QuestionType.Number && q.Number is null)
                issues.Add(new("bad_question_shape", $"\"{q.Text}\": number questions need a number spec."));
            if (q.Type == QuestionType.TextRegex && q.TextValidation is null)
                issues.Add(new("bad_question_shape", $"\"{q.Text}\": text questions need a regex spec."));

            foreach (var c in q.Choices.SelectMany(ch => ch.Contributions)
                         .Concat(q.Number?.Ranges.SelectMany(r => r.Contributions) ?? []))
                if (!dimensionIds.Contains(c.DimensionId))
                    issues.Add(new("unknown_dimension", $"\"{q.Text}\" contributes to a dimension that does not exist."));

            if (q.Number is { } num)
            {
                if (num.Min > num.Max)
                    issues.Add(new("invalid_number_bounds", $"\"{q.Text}\": min exceeds max."));
                foreach (var (a, b) in Pairs(num.Ranges))
                    if (a.From <= b.To && b.From <= a.To)
                        issues.Add(new("number_ranges_overlap", $"\"{q.Text}\": number ranges overlap."));
            }

            if (q.TextValidation is { } spec)
            {
                try { _ = new Regex(spec.RegexPattern, RegexOptions.None, TimeSpan.FromMilliseconds(200)); }
                catch (ArgumentException) { issues.Add(new("invalid_regex", $"\"{q.Text}\": invalid regex pattern.")); }
            }
        }

        // Profile mappings: every dimension mapped; ranges non-overlapping; coverage of achievable totals.
        var mapped = def.ProfileMappings.Select(m => m.DimensionId).ToHashSet();
        foreach (var d in def.Dimensions.Where(d => !mapped.Contains(d.Id)))
            issues.Add(new("unmapped_dimension", $"Dimension \"{d.Name}\" has no profile mapping."));

        foreach (var mapping in def.ProfileMappings.Where(m => dimensionIds.Contains(m.DimensionId)))
        {
            foreach (var (a, b) in Pairs(mapping.Ranges))
                if (a.From <= b.To && b.From <= a.To)
                    issues.Add(new("label_ranges_overlap", $"Label ranges \"{a.Label}\" and \"{b.Label}\" overlap."));

            var (min, max) = AchievableTotals(def, mapping.DimensionId);
            var ordered = mapping.Ranges.OrderBy(r => r.From).ToList();

            for (var total = min; total <= max; total++)
                if (!ordered.Any(r => total >= r.From && total <= r.To))
                { issues.Add(new("label_range_gap", $"Achievable total {total} maps to no label.")); break; }

            foreach (var r in ordered.Where(r => r.To < min || r.From > max))
                issues.Add(new("unreachable_label", $"Label \"{r.Label}\" can never be reached (achievable totals: {min}..{max})."));
        }

        return issues;
    }

    /// <summary>[Min, Max] a dimension's total can reach under the sum combination rule.
    /// Conservative: optional questions and numbers outside all ranges contribute 0,
    /// so 0 is always inside a question's contribution envelope unless a required
    /// single-choice question forces a minimum.</summary>
    public static (int Min, int Max) AchievableTotals(SurveyDefinition def, Guid dimensionId)
    {
        int min = 0, max = 0;
        foreach (var q in def.Questions)
        {
            switch (q.Type)
            {
                case QuestionType.SingleChoice or QuestionType.Scale:
                {
                    var points = q.Choices.Select(c => c.Contributions.Where(x => x.DimensionId == dimensionId).Sum(x => x.Points)).ToList();
                    if (points.Count == 0) break;
                    var lo = points.Min(); var hi = points.Max();
                    min += q.Required ? lo : Math.Min(0, lo);
                    max += q.Required ? hi : Math.Max(0, hi);
                    break;
                }
                case QuestionType.MultiChoice:
                {
                    // Any subset may be selected: negatives all in for min, positives all in for max.
                    var points = q.Choices.Select(c => c.Contributions.Where(x => x.DimensionId == dimensionId).Sum(x => x.Points));
                    foreach (var p in points) { if (p < 0) min += p; if (p > 0) max += p; }
                    break;
                }
                case QuestionType.Number:
                {
                    // A value can always fall outside all ranges (contributing 0), so envelope includes 0.
                    var points = (q.Number?.Ranges ?? []).Select(r => r.Contributions.Where(x => x.DimensionId == dimensionId).Sum(x => x.Points)).ToList();
                    if (points.Count == 0) break;
                    min += Math.Min(0, points.Min());
                    max += Math.Max(0, points.Max());
                    break;
                }
            }
        }
        return (min, max);
    }

    private static IEnumerable<(T A, T B)> Pairs<T>(IReadOnlyList<T> items)
    {
        for (var i = 0; i < items.Count; i++)
            for (var j = i + 1; j < items.Count; j++)
                yield return (items[i], items[j]);
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test --filter DefinitionValidatorTests`
Expected: 10 PASS.

- [ ] **Step 5: Run the whole suite and commit**

Run: `dotnet test`
Expected: all tests green.

```powershell
git add -A
git commit -m "feat(domain): definition validator with publish-blocking coverage checks"
```

---

### Task 7: Property-based tests (FsCheck)

**Files:**
- Create: `tests/ObsidianSurvey.Domain.Tests/Generators.cs`
- Create: `tests/ObsidianSurvey.Domain.Tests/ScoringPropertyTests.cs`

**Interfaces:**
- Consumes: everything above.
- Produces: `Generators.ValidSurvey()` — an FsCheck `Gen<(SurveyDefinition, AnswerSet)>` producing *validator-clean* definitions with *validator-clean* answer sets, reusable by Phase 2 integration tests.

- [ ] **Step 1: Write the generators**

`tests/ObsidianSurvey.Domain.Tests/Generators.cs`:

```csharp
using FsCheck;
using FsCheck.Fluent;
using ObsidianSurvey.Domain;

namespace ObsidianSurvey.Domain.Tests;

public static class Generators
{
    /// <summary>Valid (definition, answers) pairs: 1-3 dimensions, 1-5 choice questions,
    /// full-coverage label ranges built from AchievableTotals, answers picking arbitrary choices.</summary>
    public static Gen<(SurveyDefinition Definition, AnswerSet Answers)> ValidSurvey() =>
        from dimCount in Gen.Choose(1, 3)
        from qCount in Gen.Choose(1, 5)
        from seed in Gen.Choose(0, int.MaxValue)
        select Build(dimCount, qCount, seed);

    private static (SurveyDefinition, AnswerSet) Build(int dimCount, int qCount, int seed)
    {
        var rng = new System.Random(seed);
        var dimensions = Enumerable.Range(0, dimCount)
            .Select(i => new Dimension(Guid.NewGuid(), $"Dim{i}")).ToList();

        var questions = new List<Question>();
        for (var i = 0; i < qCount; i++)
        {
            var type = rng.Next(2) == 0 ? QuestionType.SingleChoice : QuestionType.MultiChoice;
            var choices = Enumerable.Range(0, rng.Next(2, 5)).Select(_ =>
                new Choice(Guid.NewGuid(), "choice",
                    [new ScoreContribution(dimensions[rng.Next(dimCount)].Id, rng.Next(-3, 6))])).ToList();
            questions.Add(new Question(Guid.NewGuid(), $"Q{i}", type, Required: rng.Next(2) == 0,
                choices, Number: null, TextValidation: null));
        }

        var incomplete = new SurveyDefinition(1, "Generated", questions, dimensions, []);
        var mappings = dimensions.Select(d =>
        {
            var (min, max) = DefinitionValidator.AchievableTotals(incomplete, d.Id);
            var mid = min + (max - min) / 2;
            var ranges = min == max
                ? new List<LabelRange> { new(Guid.NewGuid(), min, max, "Only") }
                : [new(Guid.NewGuid(), min, mid, "Low"), new(Guid.NewGuid(), mid + 1, max, "High")];
            return new ProfileMapping(d.Id, ranges);
        }).ToList();

        var definition = incomplete with { ProfileMappings = mappings };

        var answers = new List<Answer>();
        foreach (var q in definition.Questions)
        {
            if (!q.Required && rng.Next(3) == 0) continue; // sometimes skip optional
            var picked = q.Type == QuestionType.SingleChoice
                ? new List<Guid> { q.Choices[rng.Next(q.Choices.Count)].Id }
                : q.Choices.Where(_ => rng.Next(2) == 0).Select(c => c.Id).DefaultIfEmpty(q.Choices[0].Id).ToList();
            answers.Add(new Answer(q.Id, picked, null, null));
        }

        return (definition, new AnswerSet(answers));
    }
}
```

- [ ] **Step 2: Write the property tests**

`tests/ObsidianSurvey.Domain.Tests/ScoringPropertyTests.cs`:

```csharp
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using ObsidianSurvey.Domain;

namespace ObsidianSurvey.Domain.Tests;

public class ScoringPropertyTests
{
    private static Arbitrary<(SurveyDefinition, AnswerSet)> Arb() => Generators.ValidSurvey().ToArbitrary();

    [Property(MaxTest = 200)]
    public Property Generated_definitions_pass_the_validator() =>
        Prop.ForAll(Arb(), pair => DefinitionValidator.Validate(pair.Item1).Count == 0);

    [Property(MaxTest = 200)]
    public Property Generated_answers_pass_the_validator() =>
        Prop.ForAll(Arb(), pair => AnswerValidator.Validate(pair.Item1, pair.Item2).Count == 0);

    [Property(MaxTest = 200)]
    public Property Validated_pairs_never_throw_and_label_every_dimension() =>
        Prop.ForAll(Arb(), pair =>
        {
            var result = ScoringEngine.Score(pair.Item1, pair.Item2);
            return result.ProfileLabels.Count == pair.Item1.Dimensions.Count
                && result.DimensionScores.Count == pair.Item1.Dimensions.Count;
        });

    [Property(MaxTest = 200)]
    public Property Scoring_is_order_independent() =>
        Prop.ForAll(Arb(), pair =>
        {
            var (def, answers) = pair;
            var forward = ScoringEngine.Score(def, answers);
            var reversed = ScoringEngine.Score(def, new AnswerSet(answers.Answers.Reverse().ToList()));
            return def.Dimensions.All(d =>
                forward.DimensionScores[d.Id] == reversed.DimensionScores[d.Id]
                && forward.ProfileLabels[d.Id] == reversed.ProfileLabels[d.Id]);
        });

    [Property(MaxTest = 200)]
    public Property Recomputation_is_deterministic() =>
        Prop.ForAll(Arb(), pair =>
        {
            var first = ScoringEngine.Score(pair.Item1, pair.Item2);
            var second = ScoringEngine.Score(pair.Item1, pair.Item2);
            return first.DimensionScores.OrderBy(kv => kv.Key).SequenceEqual(second.DimensionScores.OrderBy(kv => kv.Key))
                && first.ProfileLabels.OrderBy(kv => kv.Key).SequenceEqual(second.ProfileLabels.OrderBy(kv => kv.Key));
        });

    [Property(MaxTest = 200)]
    public Property Scores_stay_within_achievable_totals() =>
        Prop.ForAll(Arb(), pair =>
        {
            var result = ScoringEngine.Score(pair.Item1, pair.Item2);
            return pair.Item1.Dimensions.All(d =>
            {
                var (min, max) = DefinitionValidator.AchievableTotals(pair.Item1, d.Id);
                var score = result.DimensionScores[d.Id];
                return score >= min && score <= max;
            });
        });
}
```

- [ ] **Step 3: Run the property tests**

Run: `dotnet test --filter ScoringPropertyTests`
Expected: 6 PASS (each 200 generated cases). A failure here is a real bug in the generator, validator, or engine — shrink output will show the minimal counterexample; fix the product code (or generator if it produced an invalid pair), never weaken the property.

- [ ] **Step 4: Run the whole suite**

Run: `dotnet test`
Expected: all green.

- [ ] **Step 5: Commit**

```powershell
git add -A
git commit -m "test(domain): property-based tests for scoring invariants"
```

---

## Self-Review (performed at plan-writing time)

- **Spec coverage (Phase 1 scope):** document model w/ `schemaVersion` + stable GUIDs (Task 2); combination rule verbatim (Task 4, Global Constraints); number semantics + unanswered-zero (Task 5); publish blockers incl. gap/overlap/unreachable/unknown-dimension (Task 6); table-driven + property-based tests incl. order-independence and deterministic recomputation (Tasks 4–7); ReDoS-bounded regex (Task 3). Persistence, API, UI, reports, GDPR, ops → Phases 2–4 by design.
- **Placeholder scan:** no TBD/TODO; every code step shows complete code.
- **Type consistency:** `ScoringEngine.Score`, `AnswerValidator.Validate`, `DefinitionValidator.Validate/AchievableTotals` signatures match across tasks; `TestDefinitions.WorkStyle()` totals (Autonomy 0–3, Rigor 0–5) match its label ranges and Task 6 expectations.
