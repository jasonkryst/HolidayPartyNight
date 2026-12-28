namespace NorthPole.Core.Games.FamilyTree;

/// <summary>One thing about the family, with the right answer and two wrong ones.</summary>
public sealed record FamilyFact(string Question, string Answer, string Wrong1, string Wrong2)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<string> Choices => [Answer, Wrong1, Wrong2];
}
